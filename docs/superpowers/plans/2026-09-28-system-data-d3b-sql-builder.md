# System.Data (Xpandables.Data) review D3b — SQL builder architecture — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's standing choice: inline execution by
> the plan author, one final whole-branch review on the most capable model). Steps use checkbox (`- [ ]`) syntax for
> tracking.

**Goal:** Replace the inheritance-based SQL builder with one fixed translator (`DataSqlBuilder`) driven by a public
data-plus-hooks dialect definition (`SqlDialectDefinition`), write every statement once into one buffer (linear build
time), make `DataQueryBuilder<TData>` immutable, replace the null-semantics flag with an enum, honour Oracle's
`''`-is-NULL rule, and take compiled-query slot nullability from the generator.

**Architecture:** Tasks in dependency order on branch `review/system-data-d3b`. First a golden SQL corpus is recorded
from today's builders (Task 1): it is the safety net of the rewrite. Then the writer and the five definitions are added
beside the old code (Task 2). Then the translator is moved onto them and `DataSqlBuilderBase` is deleted (Task 3), with
the corpus unchanged. The behaviour changes follow one per task (4–7), then docs and measurements (8) and the final
verification and review (9).

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Microsoft.Data.Sqlite 10.0.0, PublicApiGenerator 11.5.4, Testcontainers
(PostgreSQL 16, MySQL 8.4, SQL Server 2022), BenchmarkDotNet (System.Data.Benchmarks), Roslyn incremental generators
(System.Generators, netstandard2.0); BCL `StringBuilder`, `ArrayPool<char>`, `ImmutableArray<T>`,
`System.Diagnostics.Contracts.PureAttribute`.

**Spec:** `docs/superpowers/specs/2026-09-28-system-data-d3b-sql-builder-design.md` (binding; decisions B1–B4). The
owner's ruling of 2026-09-29 (below) corrects spec Section 4. The spec file is updated in the same commit as this plan.

## Owner ruling (2026-09-29): null-semantics default

Spec Section 4 said "`CSharp` default: today's default" and "`true` ↔ `Relational`". The code does the opposite:
`UseRelationalNullSemantics` is `false` by default, which emits plain `col <> @p` (SQL three-valued logic). `true`
expands comparisons so that NULL behaves as in C#. The old name described the opposite of its behaviour. Ruling:

```csharp
public enum NullSemantics { Relational = 0, CSharp = 1 }
public NullSemantics NullSemantics { get; set; }   // default Relational = today's default SQL
```

`UseRelationalNullSemantics = true` becomes `NullSemantics = NullSemantics.CSharp`. The nullable-enum-name rules of
Section 4 apply under `CSharp`. Under `Relational`, output is identical to today's.

## Global Constraints

- Version stays `10.1.0` (unreleased). Other libraries are never edited. Their breakages go to
  `docs/superpowers/pending-adjustments.md`; none are expected. System.Generators is edited: it hosts the slot-nullability
  emission.
- Public NuGet package: no public API is removed for lack of in-repo usage. Every removal or signature change is listed in
  `BREAKING-CHANGES.md` `## 10.1.0` (Before/After, **Why**, **Migration**), `MIGRATION.md` ("Migrating to Xpandables.Data
  10.1.0") and `CHANGELOG.md` (`### Xpandables.Data — System.Data review (D3b)`).
- AOT by generation: no reflection fallback, no feature switch. Nothing added to System.Data may carry
  `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`, `[DynamicallyAccessedMembers]` or
  `[UnconditionalSuppressMessage]`.
- Green after every commit (SDK container, `.superpowers/sdd/2026-09-28-system-data-d3b-sql-builder/green.sh`):
  System.Data and System.Generators build in Release with 0 warnings; System.Data.Tests and System.Generators.Tests all
  pass, the public-API snapshot included.
- Integration tests (`integration.sh`, PostgreSQL, MySQL, SQL Server) green at Tasks 3, 4 and 9.
- `DataSqlBuilder` has no virtual, abstract or protected member. Dialect behaviour varies only through
  `SqlDialectDefinition`.
- The golden corpus (`System.Data.Tests/Golden/*.approved.sql`) changes only in a task whose deliberate change it
  records (Tasks 4 and 5), and that task's ledger line names each changed case.
- **Parameter naming (plan ruling):** a parameter is named when its placeholder is written, so names follow the SQL
  text. Paging and `TOP` placeholders, INSERT values and the `RETURNING … INTO` output are reserved when the core
  creates them, as today. Only statements where a dialect writes a later-translated operand first can renumber: SQL Server
  `TOP (@p)` from a slot together with a server projection that has constants, `CHARINDEX`/`LOCATE`/`DATEADD`/`TRIM(c
  FROM x)` when both operands carry parameters. No test pins these. The CHANGELOG notes the rule.
- `DataSqlBuilderBase.IsDatabaseGeneratedIdentity` goes with the class (plan ruling): identities come from
  `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]` in the generated metadata.
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; the Apache header on new shipped files; commit
  trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- The plan specifies each test (name and exact assertion) and the shape of the implementation. The author executes
  inline.

## Review Focus

1. **Shared base queries.** A `DataQueryBuilder` kept in a field and branched per request must never leak one branch's
   joins, ordering, paging or predicates into another. Tested by Task 7 `Branches_DoNotShareState` and
   `EveryBuilderMethod_ReturnsANewInstance`.
2. **Fragments written twice.** NULL-safe expansions, boolean XOR, batched `IN` lists and SQLite `COALESCE` concat must
   never add a parameter twice or leave a placeholder without a parameter. Tested by Task 1
   `EveryPlaceholder_NamesOneParameter` (all golden cases, all dialects; re-run after Tasks 3–5).
3. **Oracle `''` beyond the three listed forms.** `string.Equals(col, "")`, a captured empty string, the case-insensitive
   `Contains("")`, and `IsNullOrWhiteSpace` on whitespace-only rows (`TRIM('  ')` is NULL on Oracle) must all follow C#.
   Tested by Task 5 `OracleEmptyString_*` (the last is a plan addition in the spirit of Section 4).
4. **A dialect derived from a built-in without overrides** must produce exactly the built-in's SQL for every construct.
   Tested by Task 3 `DerivedDialectWithoutOverrides_MatchesTheBuiltIn` (the whole golden corpus through
   `new DataSqlBuilder(new Derived…())`).
5. **Very deep expressions** (a 10,000-term `OR`, a 10,000-deep concatenation) must build in linear time, with no
   quadratic copying. Tested by Task 3 `OrChain_IsWrittenOnce` and `NestedConcat_IsWrittenOnce` (run on a 256 MB-stack
   thread, as today's recursion also needs).

---

### Task 0: Workspace and baselines

**Files:** `.superpowers/sdd/2026-09-28-system-data-d3b-sql-builder/{progress.md,green.sh,integration.sh,flow.sh,bench.sh}`
(git-ignored).

- [ ] Create the workspace with `sdd-workspace`. The ledger's first line is
  `# SDD ledger — plan: docs/superpowers/plans/2026-09-28-system-data-d3b-sql-builder.md`. The second line records the
  owner ruling on `NullSemantics` (above).
- [ ] Copy `green.sh`, `integration.sh` and `flow.sh` (with `flow-probe/` and `flow-empty/`) from
  `.superpowers/sdd/2026-09-28-system-data-d3a-generated-mapping/`, and set `W=` to the D3b workspace in each.
- [ ] Create `bench.sh`:

```bash
#!/bin/bash
# usage: bench.sh <label> — runs the SQL-building benchmarks of QueryBenchmarks in the SDK container and keeps the
# summary as bench-<label>.md.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-09-28-system-data-d3b-sql-builder
MSYS_NO_PATHCONV=1 docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
dotnet run -c Release --project System.Data.Benchmarks/System.Data.Benchmarks.csproj -p:GeneratePackageOnBuild=false -- --filter '*QueryBenchmarks.Build*' --artifacts /tmp/bdn > /src/$W/bench-$1.log 2>&1; rc=\$?
cp /tmp/bdn/results/*QueryBenchmarks-report-github.md /src/$W/bench-$1.md 2>/dev/null; tail -30 /src/$W/bench-$1.log; exit \$rc
"
```

- [ ] Run `green.sh`. Expected: both libraries at 0 warnings. Record the baseline test counts in the ledger.
- [ ] Run `bench.sh before`. Record the `BuildSelect_PreBuilt`, `BuildSelect_FromScratch`, `BuildCount_PreBuilt` and
  `BuildSelect_Compiled*` means and allocations in the ledger. No commit.

### Task 1: Golden SQL corpus

The corpus records what today's builders emit for every supported construct in every dialect. From here on it is the
contract of the rewrite.

**Files:**
- Create: `System.Data.Tests/Golden/GoldenModel.cs` (entities), `System.Data.Tests/Golden/GoldenCases.cs` (cases),
  `System.Data.Tests/Golden/SqlGoldenTests.cs` (harness), and `System.Data.Tests/Golden/{Ms,Postgre,My,Oracle,Lite}.approved.sql`
  (produced by the first run).

**Interfaces — Produces** (used by Tasks 3–7):
- `internal sealed record GoldenCase(string Name, Func<IDataSqlBuilder, SqlQueryResult> Build, DataSqlBuilderOptions? Options = null);`
- `internal static class GoldenCases { public static IReadOnlyList<GoldenCase> All { get; } }`
- `SqlGoldenTests.Create(string dialect, DataSqlBuilderOptions? options) : IDataSqlBuilder` (internal static) and
  `SqlGoldenTests.Render(Func<DataSqlBuilderOptions?, IDataSqlBuilder> create) : string` (internal static)
- Entities `GoldenOrder`, `GoldenCustomer`, `GoldenLine`, enums `GoldenStatus`, `GoldenFlags` (namespace
  `System.Data.Tests`)

- [ ] **Step 1: Write the model.** `GoldenModel.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Tests;

public enum GoldenStatus { Draft = 0, Active = 1, Closed = 2 }

[Flags]
public enum GoldenFlags { None = 0, A = 1, B = 2, C = 4 }

[DataRecord]
[Table("Orders")]
public sealed class GoldenOrder
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? Note { get; set; }

	public int Quantity { get; set; }

	public decimal Price { get; set; }

	public double Ratio { get; set; }

	public bool Active { get; set; }

	public bool? Archived { get; set; }

	public DateTime Created { get; set; }

	public DateTime? Shipped { get; set; }

	public GoldenStatus Status { get; set; }

	[Column(TypeName = "varchar(20)")]
	public GoldenStatus Stage { get; set; }

	public GoldenStatus? Review { get; set; }

	[Column(TypeName = "varchar(20)")]
	public GoldenStatus? Phase { get; set; }

	public GoldenFlags Flags { get; set; }

	public int CustomerId { get; set; }

	public int? ParentId { get; set; }

	public int? Rank { get; set; }

	[ConcurrencyCheck]
	public int Version { get; set; }
}

/// <summary>A projection target of joined queries: a plain constructor call, so the selector is translated on the server.</summary>
public sealed record GoldenPair(int Id, string? Text);

[DataRecord]
[Table("Customers", Schema = "sales")]
public sealed class GoldenCustomer
{
	[Key]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? City { get; set; }
}

[DataRecord]
[Table("Lines")]
public sealed class GoldenLine
{
	[Key]
	public int Id { get; set; }

	public int OrderId { get; set; }

	public decimal Amount { get; set; }
}
```

- [ ] **Step 2: Write the cases.** `GoldenCases.cs`. Every case builds one statement; a case that throws is recorded as
  `!! <ExceptionType>: <message>`. The captured values are static fields, so they reach the translator as member reads
  like a captured local does.

```csharp
using System.Linq.Expressions;

namespace System.Data.Tests;

internal sealed record GoldenCase(string Name, Func<IDataSqlBuilder, SqlQueryResult> Build, DataSqlBuilderOptions? Options = null);

internal static class GoldenCases
{
	private static readonly string Captured = "cap";
	private static readonly bool Yes = true;
	private static readonly bool No = false;
	private static readonly List<int> Ids = [1, 2, 3];
	private static readonly int[] IdArray = [4, 5];
	private static readonly List<int> NoIds = [];
	private static readonly List<int> FiveIds = [1, 2, 3, 4, 5];
	private static readonly List<int?> IdsWithNull = [1, null];
	private static readonly List<int?> OnlyNull = [null];
	private static readonly GoldenStatus[] Statuses = [GoldenStatus.Active, GoldenStatus.Closed];
	private static readonly DateTime Day = new(2024, 1, 1);

	internal static string Shout(string value) => value.ToUpperInvariant();

	private static readonly GoldenOrder Order = new()
	{
		Id = 7, Name = "bolt", Note = null, Quantity = 3, Price = 12.5m, Ratio = 0.25, Active = true, Archived = false,
		Created = new DateTime(2024, 5, 6, 7, 8, 9), Shipped = null, Status = GoldenStatus.Active, Stage = GoldenStatus.Closed,
		Review = null, Phase = GoldenStatus.Draft, Flags = GoldenFlags.A | GoldenFlags.C, CustomerId = 2, ParentId = null, Version = 4,
	};

	private static readonly GoldenOrder Second = new()
	{
		Id = 8, Name = "nut", Note = "n", Quantity = 1, Price = 1m, Ratio = 1, Active = false, Created = new DateTime(2024, 5, 7),
		Status = GoldenStatus.Draft, Stage = GoldenStatus.Draft, CustomerId = 3, Version = 1,
	};

	private static GoldenCase Where(string name, Expression<Func<GoldenOrder, bool>> predicate, DataSqlBuilderOptions? options = null) =>
		new(name, b => b.BuildSelect(DataQuery.For<GoldenOrder>().Where(predicate).Select(o => o.Id)), options);

	private static GoldenCase Select<TResult>(string name, IDataQuery<GoldenOrder, TResult> query, DataSqlBuilderOptions? options = null) =>
		new(name, b => b.BuildSelect(query), options);

	private static DataSqlBuilderOptions CSharpNulls() => new() { UseRelationalNullSemantics = true };

	public static IReadOnlyList<GoldenCase> All { get; } =
	[
		// Statement shapes
		Select("select.identity", DataQuery.For<GoldenOrder>().Build()),
		Select("select.anonymous", DataQuery.For<GoldenOrder>().Select(o => new { o.Id, o.Name, Total = o.Price * o.Quantity })),
		Select("select.memberinit", DataQuery.For<GoldenOrder>().Select(o => new GoldenLine { Id = o.Id, Amount = o.Price })),
		Select("select.client", DataQuery.For<GoldenOrder>().Select(o => Shout(o.Name))),
		Select("select.distinct", DataQuery.For<GoldenOrder>().Distinct().Select(o => o.Status)),
		Select("join.inner", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.Name))),
		Select("join.left.alias", DataQuery.For<GoldenOrder>().LeftJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id, "cu").Where<GoldenCustomer>((o, c) => c.City != null).Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.City))),
		Select("join.right", DataQuery.For<GoldenOrder>().RightJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select(o => o.Id)),
		Select("join.full", DataQuery.For<GoldenOrder>().FullJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select(o => o.Id)),
		Select("join.cross", DataQuery.For<GoldenOrder>().CrossJoin<GoldenCustomer>().Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.Name))),
		Select("join.self", DataQuery.For<GoldenOrder>().InnerJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "parent").Select<GoldenOrder, GoldenPair>((o, p) => new GoldenPair(o.Id, p.Name))),
		Select("join.two", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id).Where<GoldenCustomer, GoldenLine>((o, c, l) => c.City == "Paris" && l.Amount > 10m).Select(o => o.Id)),
		Select("groupby.having", DataQuery.For<GoldenOrder>().GroupBy(o => o.Status).Having(o => SqlFunctions.Count() > 1).Select(o => new { o.Status, Count = SqlFunctions.Count(), Total = SqlFunctions.Sum(o.Price) })),
		Select("groupby.anonymous", DataQuery.For<GoldenOrder>().GroupBy(o => new { o.Status, o.CustomerId }).Select(o => new { o.Status, o.CustomerId, Max = SqlFunctions.Max(o.Price), Min = SqlFunctions.Min(o.Price), Avg = SqlFunctions.Avg(o.Price), Names = SqlFunctions.CountDistinct(o.Name), Notes = SqlFunctions.Count(o.Note) })),
		Select("orderby", DataQuery.For<GoldenOrder>().OrderBy(o => o.Name).ThenByDescending(o => o.Created).Select(o => o.Id)),
		Select("orderby.joined", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).OrderBy<GoldenCustomer, string>((o, c) => c.Name).Select(o => o.Id)),
		Select("top", DataQuery.For<GoldenOrder>().Top(10).Select(o => o.Id)),
		Select("take", DataQuery.For<GoldenOrder>().Take(5).Select(o => o.Id)),
		Select("skip", DataQuery.For<GoldenOrder>().Skip(20).Select(o => o.Id)),
		Select("skip.take.ordered", DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Skip(20).Take(10).Select(o => o.Id)),
		Select("page", DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Page(2, 25).Select(o => o.Id)),
		Select("page.zero.unordered", DataQuery.For<GoldenOrder>().Page(0, 10).Select(o => o.Id)),
		new("limit", b => b.BuildSelect(DataQuery.For<GoldenOrder>().Take(10).Select(o => o.Id), 3)),
		new("exists", b => b.BuildExists(DataQuery.For<GoldenOrder>().Where(o => o.Active).Build())),
		new("exists.ordered.paged", b => b.BuildExists(DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Take(1).Build())),
		new("count", b => b.BuildCount(DataQuery.For<GoldenOrder>().Where(o => o.Quantity > 2).Build())),
		new("count.distinct", b => b.BuildCount(DataQuery.For<GoldenOrder>().Distinct().Select(o => new { o.Status, o.Name }))),
		new("count.groupby", b => b.BuildCount(DataQuery.For<GoldenOrder>().GroupBy(o => o.Status).Select(o => o.Status))),
		Select("source.table", DataQuery.For<GoldenOrder>(DataQuerySource.Table("vw_orders", "rpt")).Where(o => o.Active).Select(o => o.Id)),
		Select("source.raw", DataQuery.For<GoldenOrder>(DataQuerySource.Raw($"SELECT * FROM Orders WHERE Quantity > {3}")).Select(o => o.Id)),
		Select("source.subquery", DataQuery.For<GoldenOrder>(DataQuerySource.Subquery(DataQuery.For<GoldenOrder>().Where(o => o.Quantity > 5).Build())).Where(o => o.Price > 1m).Select(o => o.Id)),

		// Comparisons, nulls, booleans, logic
		Where("eq.int", o => o.Quantity == 3),
		Where("ne.string", o => o.Name != "x"),
		Where("lt.decimal", o => o.Price < 10m),
		Where("ge.datetime", o => o.Created >= new DateTime(2024, 1, 1)),
		Where("eq.null", o => o.Note == null),
		Where("ne.null", o => o.Note != null),
		Where("null.left", o => null == o.Note),
		Where("hasvalue", o => o.Shipped.HasValue),
		Where("not.hasvalue", o => !o.ParentId.HasValue),
		Where("bool.column", o => o.Active),
		Where("bool.not", o => !o.Active),
		Where("bool.eq.true", o => o.Active == true),
		Where("bool.ne.false", o => o.Active != false),
		Where("bool.nullable.value", o => o.Archived!.Value),
		Where("bool.nullable.getvalueordefault", o => o.Archived.GetValueOrDefault()),
		Where("bool.nullable.cast", o => (bool)o.Archived!),
		Where("and.or", o => o.Active && (o.Quantity > 1 || o.Name == "a")),
		Where("and.const.true", o => o.Active && Yes),
		Where("and.const.false", o => o.Active && No),
		Where("or.const.true", o => o.Active || Yes),
		Where("not.composite", o => !(o.Active && o.Quantity > 1)),
		Where("and.nonshort", o => o.Active & (o.Quantity > 1)),
		Where("xor.bool", o => o.Active ^ (o.Quantity > 1)),
		Where("coalesce", o => (o.Note ?? "none") == "x"),
		Where("conditional", o => (o.Quantity > 5 ? o.Price : 0m) > 1m),
		Where("arith", o => o.Quantity * 2 + 1 - o.Quantity / 3 > 4),
		Where("modulo", o => o.Quantity % 2 == 0),
		Where("negate", o => -o.Quantity < 0),
		Where("flags.and", o => (o.Flags & GoldenFlags.A) == GoldenFlags.A),
		Where("flags.or", o => (o.Flags | GoldenFlags.B) != GoldenFlags.None),
		Where("xor.int", o => (o.Quantity ^ 3) > 0),
		Where("equals.method", o => o.Quantity.Equals(3)),
		Where("getvalueordefault.arg", o => o.ParentId.GetValueOrDefault(7) == 7),
		Where("nullable.value.arith", o => o.ParentId!.Value + 1 > 2),
		Where("captured", o => o.Name == Captured),
		Where("semantics.relational.ne", o => o.Note != "x"),
		Where("semantics.relational.columns", o => o.Note == o.Name),
		Where("semantics.csharp.ne", o => o.Note != "x", CSharpNulls()),
		Where("semantics.csharp.eq.columns", o => o.Note == o.Name, CSharpNulls()),
		Where("semantics.csharp.ne.onenullable", o => o.ParentId != o.CustomerId, CSharpNulls()),
		Where("semantics.csharp.ne.bothnullable", o => o.ParentId != o.Rank, CSharpNulls()),
		Where("semantics.csharp.eq.bothnullable", o => o.ParentId == o.Rank, CSharpNulls()),

		// Enums
		Where("enum.eq", o => o.Status == GoldenStatus.Active),
		Where("enum.text.eq", o => o.Stage == GoldenStatus.Closed),
		Where("enum.name", o => o.Status.ToString() == "Active"),
		Where("enum.name.invalid", o => o.Status.ToString() == "Nope"),
		Where("enum.name.ne", o => o.Status.ToString() != "Active"),
		Where("enum.name.nullable.eq", o => o.Review.ToString() == "Active"),
		Where("enum.name.nullable.ne", o => o.Review.ToString() != "Active"),
		Where("enum.name.nullable.empty", o => o.Review.ToString() == ""),
		Where("enum.name.nullable.notempty", o => o.Review.ToString() != ""),
		Where("enum.name.nullable.text.ne", o => o.Phase.ToString() != "Active"),
		Where("enum.name.nullable.csharp.eq", o => o.Review.ToString() == "Active", CSharpNulls()),
		Where("enum.name.nullable.csharp.ne", o => o.Review.ToString() != "Active", CSharpNulls()),
		Where("enum.name.nullable.csharp.empty", o => o.Review.ToString() == "", CSharpNulls()),
		Where("enum.name.nullable.csharp.notempty", o => o.Review.ToString() != "", CSharpNulls()),
		Where("enum.name.nullable.text.csharp.ne", o => o.Phase.ToString() != "Active", CSharpNulls()),
		Where("enum.text.tostring", o => o.Stage.ToString().StartsWith("Cl")),
		Where("enum.numeric.tostring", o => o.Status.ToString().StartsWith("A")),

		// Strings
		Where("string.contains", o => o.Name.Contains("a_b%")),
		Where("string.contains.ci", o => o.Name.Contains("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.contains.ordinal", o => o.Name.Contains("ab", StringComparison.Ordinal)),
		Where("string.contains.empty", o => o.Name.Contains("")),
		Where("string.contains.empty.ci", o => o.Name.Contains("", StringComparison.OrdinalIgnoreCase)),
		Where("string.startswith", o => o.Name.StartsWith("ab")),
		Where("string.startswith.ci", o => o.Name.StartsWith("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.startswith.empty", o => o.Name.StartsWith("")),
		Where("string.endswith", o => o.Name.EndsWith("ab")),
		Where("string.endswith.ci", o => o.Name.EndsWith("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.endswith.empty", o => o.Name.EndsWith("")),
		Where("string.equals", o => o.Name.Equals("x")),
		Where("string.equals.static.ci", o => string.Equals(o.Name, "x", StringComparison.OrdinalIgnoreCase)),
		Where("string.equals.null", o => string.Equals(o.Note, null)),
		Where("string.equals.empty", o => string.Equals(o.Name, "")),
		Where("string.empty.eq", o => o.Name == ""),
		Where("string.empty.ne", o => o.Note != ""),
		Where("string.empty.captured", o => o.Name == string.Empty),
		Where("string.tolower", o => o.Name.ToLower() == "x"),
		Where("string.toupper", o => o.Name.ToUpperInvariant() == "X"),
		Where("string.trim", o => o.Name.Trim() == "x"),
		Where("string.trimstart", o => o.Name.TrimStart() == "x"),
		Where("string.trimend", o => o.Name.TrimEnd() == "x"),
		Where("string.trim.char", o => o.Name.Trim('x') == "a"),
		Where("string.trim.chars", o => o.Name.Trim('x', 'y') == "a"),
		Where("string.trimstart.char", o => o.Name.TrimStart('0') == "1"),
		Where("string.trimend.char", o => o.Name.TrimEnd('.') == "a"),
		Where("string.substring.1", o => o.Name.Substring(2) == "x"),
		Where("string.substring.2", o => o.Name.Substring(1, 3) == "abc"),
		Where("string.replace", o => o.Name.Replace("a", "b") == "x"),
		Where("string.indexof", o => o.Name.IndexOf("a") > 0),
		Where("string.indexof.ci", o => o.Name.IndexOf("a", StringComparison.OrdinalIgnoreCase) >= 0),
		Where("string.indexof.start", o => o.Name.IndexOf("a", 2) > 0),
		Where("string.concat.plus", o => o.Name + o.Note == "x"),
		Where("string.concat.three", o => string.Concat(o.Name, "-", o.Note) == "a-b"),
		Where("string.concat.interpolated", o => $"{o.Name}:{o.Quantity}" == "a:1"),
		Where("string.concat.decimal", o => o.Name + o.Price == "x"),
		Where("string.length", o => o.Name.Length > 3),
		Where("string.isnullorempty", o => string.IsNullOrEmpty(o.Note)),
		Where("string.isnullorwhitespace", o => string.IsNullOrWhiteSpace(o.Note)),

		// Dates
		Where("date.year", o => o.Created.Year == 2024),
		Where("date.month", o => o.Created.Month == 5),
		Where("date.day", o => o.Created.Day == 6),
		Where("date.hour", o => o.Created.Hour == 7),
		Where("date.minute", o => o.Created.Minute == 8),
		Where("date.second", o => o.Created.Second == 9),
		Where("date.millisecond", o => o.Created.Millisecond == 10),
		Where("date.dayofyear", o => o.Created.DayOfYear == 127),
		Where("date.dayofweek", o => o.Created.DayOfWeek == DayOfWeek.Monday),
		Where("date.date", o => o.Created.Date == Day),
		Where("date.nullable.year", o => o.Shipped!.Value.Year == 2024),
		Where("date.adddays", o => o.Created.AddDays(7) > Day),
		Where("date.addmonths", o => o.Created.AddMonths(-1) > Day),
		Where("date.addyears", o => o.Created.AddYears(1) > Day),
		Where("date.addhours", o => o.Created.AddHours(2) > Day),
		Where("date.addminutes", o => o.Created.AddMinutes(3) > Day),
		Where("date.addseconds", o => o.Created.AddSeconds(4) > Day),
		Where("date.addmilliseconds", o => o.Created.AddMilliseconds(5) > Day),

		// Math
		Where("math.abs", o => Math.Abs(o.Quantity) > 1),
		Where("math.ceiling", o => Math.Ceiling(o.Price) > 1m),
		Where("math.floor", o => Math.Floor(o.Ratio) > 1),
		Where("math.round", o => Math.Round(o.Price, MidpointRounding.AwayFromZero) > 1m),
		Where("math.round.digits", o => Math.Round(o.Price, 2, MidpointRounding.AwayFromZero) > 1m),
		Where("math.round.even", o => Math.Round(o.Price) > 1m),
		Where("math.sqrt", o => Math.Sqrt(o.Ratio) > 1),
		Where("math.pow", o => Math.Pow(o.Ratio, 2) > 1),
		Where("math.exp", o => Math.Exp(o.Ratio) > 1),
		Where("math.log", o => Math.Log(o.Ratio) > 1),
		Where("math.log10", o => Math.Log10(o.Ratio) > 1),
		Where("math.sign", o => Math.Sign(o.Quantity) > 0),

		// Sets and SqlFunctions markers
		Where("set.list", o => Ids.Contains(o.Id)),
		Where("set.array", o => IdArray.Contains(o.Id)),
		Where("set.empty", o => NoIds.Contains(o.Id)),
		Where("set.withnull", o => IdsWithNull.Contains(o.ParentId)),
		Where("set.onlynull", o => OnlyNull.Contains(o.ParentId)),
		Where("set.not", o => !Ids.Contains(o.Id)),
		Where("set.batched", o => FiveIds.Contains(o.Id), new DataSqlBuilderOptions { InClauseBatchSize = 2 }),
		Where("set.collectionparameter", o => FiveIds.Contains(o.Id), TableTypes()),
		Where("set.enum", o => Statuses.Contains(o.Status)),
		Where("set.enum.text", o => Statuses.Contains(o.Stage)),
		Where("set.and.empty", o => o.Quantity == 5 && NoIds.Contains(o.Id)),
		Where("sql.in", o => SqlFunctions.In(o.Id, Ids)),
		Where("sql.intable", o => SqlFunctions.InTable(o.Id, Ids, "dbo.IntList")),
		Where("sql.inarray", o => SqlFunctions.InArray(o.Id, Ids)),
		Where("sql.like", o => SqlFunctions.Like(o.Name, "a%")),
		Where("sql.like.escape", o => SqlFunctions.Like(o.Name, "a!%%", "!")),
		Where("sql.like.escape.quote", o => SqlFunctions.Like(o.Name, "a'%", "'")),
		Where("sql.notlike", o => SqlFunctions.NotLike(o.Name, "%z")),
		Where("sql.between", o => SqlFunctions.Between(o.Price, 1m, 5m)),
		Where("sql.exists", o => SqlFunctions.Exists("SELECT 1 FROM Lines l WHERE l.OrderId = 1")),

		// Compiled queries
		new("compiled.where.take", b => DataQuery.Compile<GoldenOrder, int, int, GoldenOrder>(a => DataQuery.For<GoldenOrder>().Where(o => o.Quantity > a.Value1).OrderBy(o => o.Id).Take(a.Value2).Build()).Bind(5, 10).BuildSelect(b)),
		new("compiled.page", b => DataQuery.Compile<GoldenOrder, int, int, int>(a => DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Page(a.Value1, a.Value2).Select(o => o.Id)).Bind(2, 20).BuildSelect(b)),
		new("compiled.skip.take", b => DataQuery.Compile<GoldenOrder, int, int, int>(a => DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Skip(a.Value1).Take(a.Value2).Select(o => o.Id)).Bind(40, 20).BuildSelect(b)),
		new("compiled.top", b => DataQuery.Compile<GoldenOrder, int, int>(a => DataQuery.For<GoldenOrder>().Top(a.Value).Select(o => o.Id)).Bind(3).BuildSelect(b)),
		new("compiled.nullable.string", b => DataQuery.Compile<GoldenOrder, string?, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Note == a.Value).Select(o => o.Id)).Bind(null).BuildSelect(b)),
		new("compiled.contains", b => DataQuery.Compile<GoldenOrder, string, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Name.Contains(a.Value)).Select(o => o.Id)).Bind("x_").BuildSelect(b)),
		new("compiled.enum.text", b => DataQuery.Compile<GoldenOrder, GoldenStatus, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Stage == a.Value).Select(o => o.Id)).Bind(GoldenStatus.Closed).BuildSelect(b)),
		new("compiled.bool", b => DataQuery.Compile<GoldenOrder, bool, int>(a => DataQuery.For<GoldenOrder>().Where(o => a.Value).Select(o => o.Id)).Bind(true).BuildSelect(b)),

		// Writes
		new("insert", b => b.BuildInsert(Order)),
		new("insert.identity", b => b.BuildInsertWithIdentity<GoldenOrder, int>(Order)),
		new("insert.batch", b => b.BuildInsertBatch([Order, Second])),
		new("update", b => b.BuildUpdate(DataQuery.For<GoldenOrder>().Where(o => o.Id == 1).Build(), DataUpdater.For<GoldenOrder>().SetProperty(o => o.Name, "x").SetProperty(o => o.Quantity, o => o.Quantity + 1))),
		new("update.source", b => b.BuildUpdate(DataQuery.For<GoldenOrder>(DataQuerySource.Table("t")).Build(), DataUpdater.For<GoldenOrder>().SetProperty(o => o.Name, "x"))),
		new("delete", b => b.BuildDelete(DataQuery.For<GoldenOrder>().Where(o => o.Quantity == 0).Build())),
		new("delete.all", b => b.BuildDelete(DataQuery.For<GoldenOrder>().Build())),
		new("update.bykey", b => b.BuildUpdateByKey(Order)),
		new("delete.bykey", b => b.BuildDeleteByKey(Order)),
	];

	private static DataSqlBuilderOptions TableTypes()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 3 };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		return options;
	}
}
```

- [ ] **Step 3: Write the harness.** `SqlGoldenTests.cs`:

```csharp
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace System.Data.Tests;

/// <summary>
/// Pins the SQL every dialect produces for every construct the translator supports (System.Data review D3b): the builder
/// architecture changes, the SQL does not. On a mismatch the test writes <c>Golden/{dialect}.received.sql</c> next to the
/// approved file and fails: review the difference, then copy the received file over the approved one.
/// </summary>
public sealed class SqlGoldenTests
{
	public static TheoryData<string> Dialects => ["Ms", "Postgre", "My", "Oracle", "Lite"];

	internal static IDataSqlBuilder Create(string dialect, DataSqlBuilderOptions? options) => dialect switch
	{
		"Ms" => new MsDataSqlBuilder(options),
		"Postgre" => new PostgreDataSqlBuilder(options),
		"My" => new MyDataSqlBuilder(options),
		"Oracle" => new OracleDataSqlBuilder(options),
		_ => new LiteDataSqlBuilder(options),
	};

	[Theory]
	[MemberData(nameof(Dialects))]
	public void Sql_MatchesTheApprovedCorpus(string dialect) =>
		AssertMatchesApproved(dialect, Render(options => Create(dialect, options)));

	[Theory]
	[MemberData(nameof(Dialects))]
	public void EveryPlaceholder_NamesOneParameter(string dialect)
	{
		string prefix = dialect == "Oracle" ? ":" : "@";
		foreach (GoldenCase golden in GoldenCases.All)
		{
			SqlQueryResult result;
			try
			{
				result = golden.Build(Create(dialect, golden.Options));
			}
			catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
			{
				continue;
			}

			Assert.True(
				result.Parameters.Select(parameter => parameter.Name).Distinct().Count() == result.Parameters.Count,
				$"{golden.Name}: duplicate parameter names");
			foreach (Match placeholder in Regex.Matches(result.Sql, Regex.Escape(prefix) + @"p\d+\b"))
			{
				Assert.True(
					result.Parameters.Any(parameter => prefix + parameter.Name == placeholder.Value),
					$"{golden.Name}: {placeholder.Value} has no parameter");
			}
		}
	}

	internal static void AssertMatchesApproved(string dialect, string received)
	{
		string directory = Path.Combine(TestsSourceDirectory(), "Golden");
		string approvedPath = Path.Combine(directory, $"{dialect}.approved.sql");
		string receivedPath = Path.Combine(directory, $"{dialect}.received.sql");
		string approved = File.Exists(approvedPath) ? File.ReadAllText(approvedPath).Replace("\r\n", "\n", StringComparison.Ordinal) : string.Empty;
		if (string.Equals(received, approved, StringComparison.Ordinal))
		{
			File.Delete(receivedPath);
			return;
		}

		File.WriteAllText(receivedPath, received.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(true));
		Assert.Fail($"The {dialect} SQL differs from {approvedPath}. Review {receivedPath} and copy it over the approved file when the difference is intended.");
	}

	internal static string Render(Func<DataSqlBuilderOptions?, IDataSqlBuilder> create)
	{
		var text = new StringBuilder();
		foreach (GoldenCase golden in GoldenCases.All)
		{
			text.Append("=== ").Append(golden.Name).Append('\n');
			try
			{
				SqlQueryResult result = golden.Build(create(golden.Options));
				text.Append(result.Sql.Replace("\r\n", "\n", StringComparison.Ordinal)).Append('\n');
				foreach (SqlParameter parameter in result.Parameters)
				{
					text.Append(Describe(parameter)).Append('\n');
				}
			}
			catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
			{
				text.Append("!! ").Append(exception.GetType().Name).Append(": ").Append(exception.Message).Append('\n');
			}
		}

		return text.ToString();
	}

	private static string Describe(SqlParameter parameter)
	{
		var line = new StringBuilder("  ").Append(parameter.Name).Append(" = ").Append(Format(parameter.Value));
		if (parameter.Type is not null)
		{
			line.Append(" (").Append(parameter.Type.Name).Append(')');
		}

		if (parameter.ArgumentIndex >= 0)
		{
			line.Append(" [slot ").Append(parameter.ArgumentIndex).Append(parameter.ArgumentTransform is null ? "]" : ", transformed]");
		}

		if (parameter.Kind != SqlParameterKind.Scalar)
		{
			line.Append(" [").Append(parameter.Kind).Append(' ').Append(parameter.TypeName ?? parameter.ElementType?.Name).Append(" x").Append(parameter.Values?.Count ?? 0).Append(']');
		}

		if (parameter.Direction != ParameterDirection.Input)
		{
			line.Append(" [").Append(parameter.Direction).Append(']');
		}

		return line.ToString();
	}

	private static string Format(object? value) => value switch
	{
		null => "NULL",
		string text => $"'{text}'",
		DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
		Enum member => $"{member.GetType().Name}.{member}",
		IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
		_ => value.ToString() ?? string.Empty,
	};

	private static string TestsSourceDirectory() =>
		typeof(SqlGoldenTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir")
			.Value!;
}
```

- [ ] **Step 4: Run it.** Run `green.sh "FullyQualifiedName~SqlGoldenTests"`. Expected: 5 FAIL on
  `Sql_MatchesTheApprovedCorpus` (no approved files; five `*.received.sql` written). `EveryPlaceholder_NamesOneParameter`
  passes. If it fails for a case, today's builder emits an unbound placeholder. That is a pre-existing bug: record it in
  the ledger, and ask the owner before fixing it in this review.
- [ ] **Step 5: Review and approve.** Read each `received.sql`. Check that every case produced SQL or the expected
  `!!` line: `join.right`/`join.full` on SQLite, `string.trim.chars` on MySQL, `string.indexof.start`,
  `string.concat.decimal`, `math.round.even`, `enum.numeric.tostring`, `sql.intable` outside SQL Server, `sql.inarray`
  outside PostgreSQL, `update.source`. Rename each file to `*.approved.sql`. Re-run: Expected PASS (10 tests).
- [ ] **Step 6: Commit** (`git add System.Data.Tests/Golden`):
  "Record the golden SQL corpus of the five dialects (System.Data review D3b)".

### Task 2: The writer, the fragments and the five dialect definitions

This task only adds code, beside `DataSqlBuilderBase`, which stays untouched. The definitions reproduce each override
of today's builders exactly.

**Files:**
- Create: `System.Data/SqlWriter.cs`, `System.Data/SqlFragment.cs`, `System.Data/SqlDialectKinds.cs` (`SqlTrimKind`,
  `SqlLikeKind`, `SqlBitwiseKind`), `System.Data/SqlValueSet.cs`, `System.Data/SqlIdentityInsert.cs`,
  `System.Data/SqlDialectDefinition.cs`, `System.Data/SqlServerDialect.cs`, `System.Data/PostgreSqlDialect.cs`,
  `System.Data/MySqlDialect.cs`, `System.Data/OracleDialect.cs`, `System.Data/SqliteDialect.cs`
- Test: `System.Data.Tests/SqlDialectDefinitionTests.cs`, `System.Data.Tests/SqlWriterTests.cs`
- Modify: `System.Data.Tests/PublicApi/Xpandables.Data.approved.txt` (new types)

**Interfaces — Produces** (exact; Task 3 consumes them):
- `public sealed class SqlWriter` with `Write(string)`, `Write(char)`, `Write(int)`, `Write(SqlFragment)`,
  `WriteParameter(Func<string, SqlParameter> create)`, `WriteInLists(SqlFragment column, SqlValueSet set, int batchSize)`,
  each returning `SqlWriter`. Internal: `SqlWriter(string parameterPrefix)`,
  `SqlWriter(string parameterPrefix, List<SqlParameter> parameters)`, `ParameterPrefix`, `Parameters`, `Length`,
  `Literal(string)`, `Defer(Action<SqlWriter>)`, `ParameterReference(Func<string, SqlParameter>)` (adds now, returns
  `"@pN"`), `SpanEquals(int start, string text)`, `Truncate(int length)`, `Cut(int start)` (returns and removes the text
  from `start`), `RemoveAt(int index, int count)`, `ToResult()` (`SqlQueryResult`), `static long AppendedCharacters`
  (thread-static).
- `public readonly struct SqlFragment : IEquatable<SqlFragment>` with `public bool IsZero { get; }`.
- `public enum SqlTrimKind { Both, Start, End }`, `public enum SqlLikeKind { Contains, StartsWith, EndsWith }`,
  `public enum SqlBitwiseKind { And, Or, ExclusiveOr }`.
- `public sealed class SqlValueSet` with `Values`, `ElementType`, `TableTypeName`, `RequireProviderBinding`. Internal
  constructor `SqlValueSet(IReadOnlyList<object?> values, Type elementType, string? tableTypeName, bool requireProviderBinding, Func<string, object?, SqlParameter> createParameter)`.
- `public readonly record struct SqlIdentityInsert(string Table, string Columns, string Values, string IdentityColumn, Type IdentityType);`
- `public abstract class SqlDialectDefinition` with the members listed in Step 3, the shared instances `SqlServer`,
  `PostgreSql`, `MySql`, `Oracle`, `Sqlite`, and five public non-sealed subclasses with public parameterless
  constructors: `SqlServerDialect`, `PostgreSqlDialect`, `MySqlDialect`, `OracleDialect`, `SqliteDialect`.

- [ ] **Step 1: Write the failing writer tests.** `SqlWriterTests.cs` reaches the internal members through reflection,
  the same way `SelectorCacheTests` does. Helper:

```csharp
internal static class Writers
{
	private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

	public static SqlWriter Create(string prefix = "@") =>
		(SqlWriter)Activator.CreateInstance(typeof(SqlWriter), Internal, null, [prefix], null)!;

	public static SqlFragment Literal(SqlWriter writer, string text) =>
		(SqlFragment)typeof(SqlWriter).GetMethod("Literal", Internal)!.Invoke(writer, [text])!;

	public static SqlFragment Defer(SqlWriter writer, Action<SqlWriter> render) =>
		(SqlFragment)typeof(SqlWriter).GetMethod("Defer", Internal)!.Invoke(writer, [render])!;

	public static SqlQueryResult Result(SqlWriter writer) =>
		(SqlQueryResult)typeof(SqlWriter).GetMethod("ToResult", Internal)!.Invoke(writer, null)!;

	public static long Appended() =>
		(long)typeof(SqlWriter).GetProperty("AppendedCharacters", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}
```

  The tests:
  - `Write_AppendsInOrder`: `Write("a").Write('b').Write(12)` gives `"ab12"`.
  - `Fragment_RendersOnFirstWrite_AndCopiesAfter`: a deferred fragment whose render writes `"x"` and increments a
    counter, written twice: text `"x x"` (written as `Write(f).Write(' ').Write(f)`), counter `1`.
  - `Fragment_ParametersAreAddedOnce`: a deferred fragment that calls `WriteParameter(n => new SqlParameter { Name = n, Value = 1 })`,
    written twice: SQL `"@p0 = @p0"`, one parameter.
  - `WriteParameter_NamesInTextOrder`: two `WriteParameter` calls give `"@p0, @p1"`. A `create` returning another name
    throws `ArgumentException`.
  - `Literal_Zero_IsZero`: `Literal(w, "0").IsZero` is true; `Literal(w, "10").IsZero` and a deferred fragment's
    `IsZero` are false.
  - `ForeignFragment_Throws`: writing a fragment of writer A into writer B throws `ArgumentException`.
  - `WriteInLists_BatchesAndCopiesTheColumn`: column literal `"c"`, three values, batch 2: `"((c IN (@p0, @p1)) OR (c IN (@p2)))"`.
    With batch 5: `"(c IN (@p0, @p1, @p2))"`.
  - `AppendedCharacters_CountsEveryAppend`: the difference before/after `Write("abc")` is 3.

  Run `green.sh "FullyQualifiedName~SqlWriterTests"`. Expected: compile failure (`SqlWriter` does not exist).

- [ ] **Step 2: Write `SqlFragment`, the kinds, `SqlValueSet`, `SqlIdentityInsert` and `SqlWriter`.**

```csharp
// SqlFragment.cs
namespace System.Data;

/// <summary>
/// A piece of SQL handed to a dialect hook, such as an operand. The hook writes it with <see cref="SqlWriter.Write(SqlFragment)"/>:
/// the first write translates it in place, and a later write copies the text already written, so a hook may use an
/// operand twice at no extra cost and without adding its parameters twice. Only the SQL builder creates fragments.
/// </summary>
public readonly struct SqlFragment : IEquatable<SqlFragment>
{
	internal SqlFragment(SqlWriter owner, int index)
	{
		Owner = owner;
		Index = index;
	}

	internal SqlWriter? Owner { get; }

	internal int Index { get; }

	/// <summary>Gets whether the fragment is the literal <c>0</c>: a paging value written in the query, not a parameter.</summary>
	public bool IsZero => Owner is not null && Owner.IsZeroLiteral(Index);

	/// <inheritdoc/>
	public bool Equals(SqlFragment other) => ReferenceEquals(Owner, other.Owner) && Index == other.Index;

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is SqlFragment other && Equals(other);

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Owner, Index);

	/// <summary>Compares two fragments.</summary>
	public static bool operator ==(SqlFragment left, SqlFragment right) => left.Equals(right);

	/// <summary>Compares two fragments.</summary>
	public static bool operator !=(SqlFragment left, SqlFragment right) => !left.Equals(right);
}
```

```csharp
// SqlDialectKinds.cs
namespace System.Data;

/// <summary>Which side of a string <see cref="SqlDialectDefinition.WriteTrim"/> removes characters from.</summary>
public enum SqlTrimKind
{
	/// <summary><see cref="string.Trim()"/>: both sides.</summary>
	Both,

	/// <summary><see cref="string.TrimStart()"/>: the leading characters.</summary>
	Start,

	/// <summary><see cref="string.TrimEnd()"/>: the trailing characters.</summary>
	End,
}

/// <summary>Which string test <see cref="SqlDialectDefinition.WriteLike"/> translates.</summary>
public enum SqlLikeKind
{
	/// <summary><see cref="string.Contains(string)"/>.</summary>
	Contains,

	/// <summary><see cref="string.StartsWith(string)"/>.</summary>
	StartsWith,

	/// <summary><see cref="string.EndsWith(string)"/>.</summary>
	EndsWith,
}

/// <summary>Which bitwise operator <see cref="SqlDialectDefinition.WriteBitwise"/> translates.</summary>
public enum SqlBitwiseKind
{
	/// <summary><c>&amp;</c>.</summary>
	And,

	/// <summary><c>|</c>.</summary>
	Or,

	/// <summary><c>^</c>.</summary>
	ExclusiveOr,
}
```

```csharp
// SqlIdentityInsert.cs
namespace System.Data;

/// <summary>
/// The parts of a single-row INSERT whose generated key the statement returns, for
/// <see cref="SqlDialectDefinition.WriteInsertWithIdentity"/>. Every part is already SQL text: the quoted table, the
/// parenthesized column list, the parenthesized value list (its parameters are declared) and the quoted identity column.
/// </summary>
/// <param name="Table">The quoted table name.</param>
/// <param name="Columns">The parenthesized column list.</param>
/// <param name="Values">The parenthesized value list.</param>
/// <param name="IdentityColumn">The quoted identity column.</param>
/// <param name="IdentityType">The CLR type of the identity, for an output parameter.</param>
public readonly record struct SqlIdentityInsert(string Table, string Columns, string Values, string IdentityColumn, Type IdentityType);
```

```csharp
// SqlValueSet.cs
namespace System.Data;

/// <summary>
/// The values a set-membership test (<c>Contains</c>, <see cref="SqlFunctions.In{T}"/>, <see cref="SqlFunctions.InTable{T}"/>,
/// <see cref="SqlFunctions.InArray{T}"/>) compares a column with, for <see cref="SqlDialectDefinition.WriteCollectionMembership"/>.
/// </summary>
public sealed class SqlValueSet
{
	private readonly Func<string, object?, SqlParameter> _createParameter;

	internal SqlValueSet(
		IReadOnlyList<object?> values,
		Type elementType,
		string? tableTypeName,
		bool requireProviderBinding,
		Func<string, object?, SqlParameter> createParameter)
	{
		Values = values;
		ElementType = elementType;
		TableTypeName = tableTypeName;
		RequireProviderBinding = requireProviderBinding;
		_createParameter = createParameter;
	}

	/// <summary>Gets the values: never empty, and never <see langword="null"/> (a null is tested with <c>IS NULL</c> by the builder).</summary>
	public IReadOnlyList<object?> Values { get; }

	/// <summary>Gets the CLR type of the column, without <see cref="Nullable{T}"/>.</summary>
	public Type ElementType { get; }

	/// <summary>Gets the SQL Server table type named by <see cref="SqlFunctions.InTable{T}"/>, or <see langword="null"/>.</summary>
	public string? TableTypeName { get; }

	/// <summary>
	/// Gets whether the query asked for a table-valued or array parameter (<see cref="SqlFunctions.InTable{T}"/>,
	/// <see cref="SqlFunctions.InArray{T}"/>): a dialect that cannot bind one throws instead of writing <c>IN</c> lists.
	/// </summary>
	public bool RequireProviderBinding { get; }

	/// <summary>Creates the parameter of one value, typed like the column (an enum on a text column is bound by name).</summary>
	internal SqlParameter CreateParameter(string name, object? value) => _createParameter(name, value);
}
```

```csharp
// SqlWriter.cs
using System.Buffers;
using System.Globalization;
using System.Text;

namespace System.Data;

/// <summary>
/// The buffer a SQL statement is written into, once, from start to end. Dialect hooks write their SQL into it
/// (<see cref="SqlDialectDefinition"/>). A statement's build time is therefore linear in its size: no piece of text is
/// copied into the one enclosing it.
/// </summary>
public sealed class SqlWriter
{
	private const int NotWritten = -1;
	private const int Writing = -2;
	private const int Discarded = -3;

	[ThreadStatic]
	private static long _appendedCharacters;

	[ThreadStatic]
	private static StringBuilder? _cachedText;

	private readonly List<Entry> _fragments = [];
	private StringBuilder _text;

	internal SqlWriter(string parameterPrefix)
		: this(parameterPrefix, [])
	{
	}

	internal SqlWriter(string parameterPrefix, List<SqlParameter> parameters)
	{
		ParameterPrefix = parameterPrefix;
		Parameters = parameters;
		_text = _cachedText ?? new StringBuilder(256);
		_cachedText = null;
	}

	/// <summary>The characters appended by every writer of the current thread: read by the tests, through reflection, to prove the linear build.</summary>
	internal static long AppendedCharacters => _appendedCharacters;

	internal string ParameterPrefix { get; }

	internal List<SqlParameter> Parameters { get; }

	internal int Length => _text.Length;

	/// <summary>Appends SQL text.</summary>
	/// <param name="text">The text.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		_text.Append(text);
		_appendedCharacters += text.Length;
		return this;
	}

	/// <summary>Appends one character.</summary>
	/// <param name="value">The character.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(char value)
	{
		_text.Append(value);
		_appendedCharacters++;
		return this;
	}

	/// <summary>Appends an integer, formatted with the invariant culture.</summary>
	/// <param name="value">The integer.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(int value) => Write(value.ToString(CultureInfo.InvariantCulture));

	/// <summary>
	/// Appends a fragment. The first write translates it here; a later write copies the text the first one produced, so
	/// its parameters are declared once.
	/// </summary>
	/// <param name="fragment">A fragment the builder handed to the hook writing this statement.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(SqlFragment fragment)
	{
		if (!ReferenceEquals(fragment.Owner, this))
		{
			throw new ArgumentException("The fragment belongs to another statement.", nameof(fragment));
		}

		Entry entry = _fragments[fragment.Index];
		switch (entry.Start)
		{
			case >= 0:
				CopyWithin(entry.Start, entry.Length);
				return this;
			case Writing:
				throw new InvalidOperationException("A fragment cannot contain itself.");
			case Discarded:
				throw new InvalidOperationException("The fragment was written in text that was discarded.");
		}

		int start = _text.Length;
		_fragments[fragment.Index] = entry with { Start = Writing };
		if (entry.Text is not null)
		{
			Write(entry.Text);
		}
		else
		{
			entry.Render!(this);
		}

		_fragments[fragment.Index] = entry with { Start = start, Length = _text.Length - start };
		return this;
	}

	/// <summary>
	/// Declares a parameter and appends its placeholder. Parameters are named in the order their placeholders are written:
	/// <paramref name="create"/> receives the name and must return a parameter with that name.
	/// </summary>
	/// <param name="create">Builds the parameter from its name.</param>
	/// <returns>This writer.</returns>
	public SqlWriter WriteParameter(Func<string, SqlParameter> create) => Write(ParameterReference(create));

	/// <summary>
	/// Appends <c>(column IN (@p0, @p1, …))</c>, split into <c>OR</c>-ed lists of at most <paramref name="batchSize"/>
	/// values, with one parameter per value, typed like the column.
	/// </summary>
	/// <param name="column">The column.</param>
	/// <param name="set">The values.</param>
	/// <param name="batchSize">The most values in one list.</param>
	/// <returns>This writer.</returns>
	public SqlWriter WriteInLists(SqlFragment column, SqlValueSet set, int batchSize)
	{
		ArgumentNullException.ThrowIfNull(set);
		ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

		// NOT composition stays correct: the builder wraps this in (NOT ...), and NOT (A OR B) is (NOT A) AND (NOT B).
		bool batched = set.Values.Count > batchSize;
		if (batched)
		{
			Write('(');
		}

		for (int offset = 0; offset < set.Values.Count; offset += batchSize)
		{
			if (offset > 0)
			{
				Write(" OR ");
			}

			Write('(').Write(column).Write(" IN (");
			int count = Math.Min(batchSize, set.Values.Count - offset);
			for (int i = 0; i < count; i++)
			{
				if (i > 0)
				{
					Write(", ");
				}

				object? value = set.Values[offset + i];
				WriteParameter(name => set.CreateParameter(name, value));
			}

			Write("))");
		}

		if (batched)
		{
			Write(')');
		}

		return this;
	}

	internal SqlFragment Literal(string text) => Add(new Entry(text, null, NotWritten, 0));

	internal SqlFragment Defer(Action<SqlWriter> render) => Add(new Entry(null, render, NotWritten, 0));

	/// <summary>Declares a parameter now and returns its placeholder, for text the caller writes later (INSERT rows, paging values).</summary>
	internal string ParameterReference(Func<string, SqlParameter> create)
	{
		ArgumentNullException.ThrowIfNull(create);
		string name = string.Create(CultureInfo.InvariantCulture, $"p{Parameters.Count}");
		SqlParameter parameter = create(name);
		if (!string.Equals(parameter.Name, name, StringComparison.Ordinal))
		{
			throw new ArgumentException($"The parameter must be named '{name}', the name it was given.", nameof(create));
		}

		Parameters.Add(parameter);
		return ParameterPrefix + name;
	}

	internal bool IsZeroLiteral(int index) => _fragments[index].Text == "0";

	/// <summary>Returns whether the text written from <paramref name="start"/> to the end is exactly <paramref name="text"/>.</summary>
	internal bool SpanEquals(int start, string text)
	{
		if (_text.Length - start != text.Length)
		{
			return false;
		}

		for (int i = 0; i < text.Length; i++)
		{
			if (_text[start + i] != text[i])
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>Removes the text from <paramref name="length"/> on. A fragment written there can no longer be written.</summary>
	internal void Truncate(int length)
	{
		_text.Length = length;
		DiscardFrom(length);
	}

	/// <summary>Returns the text from <paramref name="start"/> to the end and removes it.</summary>
	internal string Cut(int start)
	{
		string text = _text.ToString(start, _text.Length - start);
		Truncate(start);
		return text;
	}

	/// <summary>Removes <paramref name="count"/> characters at <paramref name="index"/>. Only for the rare case where an opening parenthesis turns out unneeded.</summary>
	internal void RemoveAt(int index, int count)
	{
		_ = _text.Remove(index, count);
		DiscardFrom(index);
	}

	/// <summary>Completes the statement: its text and the parameters its placeholders name.</summary>
	internal SqlQueryResult ToResult()
	{
		string sql = _text.ToString();
		if (_text.Capacity <= 16 * 1024)
		{
			_ = _text.Clear();
			_cachedText = _text;
		}

		_text = new StringBuilder(0);
		return new SqlQueryResult(sql, Parameters);
	}

	/// <inheritdoc/>
	public override string ToString() => _text.ToString();

	private SqlFragment Add(Entry entry)
	{
		_fragments.Add(entry);
		return new SqlFragment(this, _fragments.Count - 1);
	}

	private void CopyWithin(int start, int length)
	{
		char[] buffer = ArrayPool<char>.Shared.Rent(length);
		try
		{
			_text.CopyTo(start, buffer, 0, length);
			_ = _text.Append(buffer, 0, length);
			_appendedCharacters += length;
		}
		finally
		{
			ArrayPool<char>.Shared.Return(buffer);
		}
	}

	private void DiscardFrom(int position)
	{
		for (int i = 0; i < _fragments.Count; i++)
		{
			if (_fragments[i].Start >= position || (_fragments[i].Start >= 0 && _fragments[i].Start + _fragments[i].Length > position))
			{
				_fragments[i] = _fragments[i] with { Start = Discarded };
			}
		}
	}

	private readonly record struct Entry(string? Text, Action<SqlWriter>? Render, int Start, int Length);
}
```

  `DiscardFrom` walks every fragment of the statement. It runs only when text is discarded (a folded `(1 = 1)`, a
  cut column list), so it is not on the per-node path. If the Task 3 linear tests show it on the hot path, keep the
  entries in write order and walk backwards from the end, stopping at the first entry before `position`.

  Run `green.sh "FullyQualifiedName~SqlWriterTests"`. Expected: PASS.

- [ ] **Step 3: Write `SqlDialectDefinition`.** Every default reproduces `DataSqlBuilderBase` (the SQL Server–flavoured
  base). Every hook is `public virtual` so that a derived definition, or another definition, can call it.

```csharp
// SqlDialectDefinition.cs
using System.Globalization;

namespace System.Data;

/// <summary>
/// Describes a SQL dialect to <see cref="DataSqlBuilder"/>: its data (parameter prefix, limits, literals) and a small set
/// of hooks that write the constructs dialects spell differently. The builder owns every translation rule; a definition
/// only says how its database writes them.
/// </summary>
/// <remarks>
/// <para>Adjust a dialect by deriving from its built-in definition (<see cref="SqlServerDialect"/>,
/// <see cref="PostgreSqlDialect"/>, <see cref="MySqlDialect"/>, <see cref="OracleDialect"/>, <see cref="SqliteDialect"/>)
/// and overriding what differs, then pass it to <see cref="DataSqlBuilder(SqlDialectDefinition, DataSqlBuilderOptions?)"/>.</para>
/// <para>A definition must be stateless: one instance is shared by every statement, on every thread.</para>
/// <para>A hook receives its operands as <see cref="SqlFragment"/>s and writes them with <see cref="SqlWriter.Write(SqlFragment)"/>.</para>
/// </remarks>
public abstract class SqlDialectDefinition
{
	/// <summary>Gets the shared SQL Server definition.</summary>
	public static SqlDialectDefinition SqlServer { get; } = new SqlServerDialect();

	/// <summary>Gets the shared PostgreSQL definition.</summary>
	public static SqlDialectDefinition PostgreSql { get; } = new PostgreSqlDialect();

	/// <summary>Gets the shared MySQL definition.</summary>
	public static SqlDialectDefinition MySql { get; } = new MySqlDialect();

	/// <summary>Gets the shared Oracle definition.</summary>
	public static SqlDialectDefinition Oracle { get; } = new OracleDialect();

	/// <summary>Gets the shared SQLite definition.</summary>
	public static SqlDialectDefinition Sqlite { get; } = new SqliteDialect();

	/// <summary>Gets which dialect this is: it selects the provider's parameter types.</summary>
	public abstract SqlDialect Dialect { get; }

	/// <summary>Gets the parameter prefix: <c>@</c> or <c>:</c>.</summary>
	public abstract string ParameterPrefix { get; }

	/// <summary>Gets the SQL keyword of a row limit written before the columns (<c>TOP</c>), used when <see cref="LimitBeforeColumns"/> is true.</summary>
	public abstract string LimitKeyword { get; }

	/// <summary>Gets whether a row limit without an offset is written before the columns (SQL Server <c>TOP</c>).</summary>
	public abstract bool LimitBeforeColumns { get; }

	/// <summary>Gets the most parameters one command may carry. A batch insert is split to stay below it. Default: SQL Server's 2100.</summary>
	public virtual int MaxParametersPerCommand => 2100;

	/// <summary>Gets the most rows one multi-row <c>INSERT … VALUES</c> may carry. Default: SQL Server's 1000.</summary>
	public virtual int MaxRowsPerInsert => 1000;

	/// <summary>
	/// Gets the most values in one <c>IN</c> list before the test is split into <c>OR</c>-ed lists. It bounds one list, not
	/// the parameters of the command. Default: 1000.
	/// </summary>
	public virtual int MaxInClauseValues => 1000;

	/// <summary>Gets the literal of a true boolean. Default: <c>1</c>.</summary>
	public virtual string TrueLiteral => "1";

	/// <summary>Gets the literal of a false boolean. Default: <c>0</c>.</summary>
	public virtual string FalseLiteral => "0";

	/// <summary>Gets the clause a SELECT without a table needs (Oracle before 23ai: <c> FROM DUAL</c>). Default: none.</summary>
	public virtual string ExistsFromClause => string.Empty;

	/// <summary>Gets whether <c>RIGHT</c> and <c>FULL</c> joins exist. When false (SQLite), such a join throws <see cref="NotSupportedException"/>.</summary>
	public virtual bool SupportsRightAndFullJoins => true;

	/// <summary>
	/// Gets whether the empty string is NULL (Oracle). When true, the builder writes comparisons with <c>""</c> as
	/// <c>IS NULL</c> tests so that the result is the one C# gives.
	/// </summary>
	public virtual bool EmptyStringIsNull => false;

	/// <summary>Quotes an identifier, escaping any quote character inside it so that the name cannot end early.</summary>
	/// <param name="identifier">The unquoted identifier.</param>
	/// <returns>The quoted identifier.</returns>
	public abstract string QuoteIdentifier(string identifier);

	/// <summary>
	/// Writes the paging clause at the end of a SELECT. <paramref name="skip"/> and <paramref name="take"/> are a literal or,
	/// in a compiled query, a parameter; <see langword="null"/> when not set. A limit already written before the columns is
	/// not passed again.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="skip">The rows to skip.</param>
	/// <param name="take">The most rows to return.</param>
	/// <param name="hasOrderBy">Whether the statement has an <c>ORDER BY</c>, which some paging syntaxes require.</param>
	public abstract void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy);

	/// <summary>
	/// Writes a single-row INSERT that returns its generated key. The default is SQL Server's <c>OUTPUT INSERTED</c>, and
	/// any other dialect must override it: retrieving a generated key has no portable form.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="insert">The parts of the INSERT.</param>
	public virtual void WriteInsertWithIdentity(SqlWriter writer, SqlIdentityInsert insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (Dialect is not SqlDialect.SqlServer)
		{
			throw new NotSupportedException(
				$"{nameof(IDataSqlBuilder.BuildInsertWithIdentity)} has no dialect-agnostic form. " +
				$"The {Dialect} definition must override {nameof(WriteInsertWithIdentity)} with the syntax that engine uses to return a " +
				"generated key (for example RETURNING, LAST_INSERT_ID, or an OUTPUT parameter).");
		}

		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns)
			.Write(" OUTPUT INSERTED.").Write(insert.IdentityColumn).Write(" VALUES ").Write(insert.Values).Write("; ");
	}

	/// <summary>Writes one statement inserting several rows. Default: a multi-row <c>VALUES</c>.</summary>
	/// <param name="writer">The statement.</param>
	/// <param name="table">The quoted table.</param>
	/// <param name="columns">The parenthesized column list.</param>
	/// <param name="rows">The parenthesized value list of each row.</param>
	public virtual void WriteInsertBatch(SqlWriter writer, string table, string columns, IReadOnlyList<string> rows)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(rows);
		writer.Write("INSERT INTO ").Write(table).Write(' ').Write(columns).Write(" VALUES ");
		for (int i = 0; i < rows.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			writer.Write(rows[i]);
		}
	}

	/// <summary>
	/// Writes string concatenation. A NULL operand counts as the empty string, as in C#. Default: <c>CONCAT</c>, which
	/// ignores NULL arguments on SQL Server and PostgreSQL.
	/// </summary>
	public virtual void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CONCAT(").Write(left).Write(", ").Write(right).Write(')');
	}

	/// <summary>
	/// Writes the length of a string. Default: T-SQL <c>LEN</c>, which ignores trailing spaces (<c>LENGTH</c> and
	/// <c>CHAR_LENGTH</c> do not).
	/// </summary>
	public virtual void WriteLength(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("LEN(").Write(operand).Write(')');
	}

	/// <summary>Writes a substring. <paramref name="oneBasedStart"/> is already 1-based; a null <paramref name="length"/> means "to the end".</summary>
	public virtual void WriteSubstring(SqlWriter writer, SqlFragment operand, SqlFragment oneBasedStart, SqlFragment? length)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("SUBSTRING(").Write(operand).Write(", ").Write(oneBasedStart).Write(", ");
		if (length is SqlFragment count)
		{
			writer.Write(count);
		}
		else
		{
			WriteLength(writer, operand);
		}

		writer.Write(')');
	}

	/// <summary>
	/// Writes the 0-based index of <paramref name="search"/> in <paramref name="operand"/>, or <c>-1</c>. The operands come
	/// in logical order (haystack, needle): <c>CHARINDEX</c> and <c>LOCATE</c> take them the other way round.
	/// </summary>
	public virtual void WriteIndexOf(SqlWriter writer, SqlFragment operand, SqlFragment search)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(CHARINDEX(").Write(search).Write(", ").Write(operand).Write(") - 1)");
	}

	/// <summary>
	/// Writes <see cref="string.Trim()"/>, <see cref="string.TrimStart()"/> or <see cref="string.TrimEnd()"/>. Without
	/// <paramref name="characters"/> white space is removed; otherwise every character of the parameter
	/// <paramref name="characters"/> (<paramref name="count"/> of them). Default: <c>LTRIM(RTRIM(x))</c>, and SQL Server
	/// 2022's <c>TRIM(chars FROM x)</c>, <c>LTRIM(x, chars)</c>, <c>RTRIM(x, chars)</c>.
	/// </summary>
	public virtual void WriteTrim(SqlWriter writer, SqlTrimKind kind, SqlFragment operand, SqlFragment? characters, int count)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (characters is not SqlFragment set)
		{
			_ = kind switch
			{
				SqlTrimKind.Start => writer.Write("LTRIM(").Write(operand).Write(')'),
				SqlTrimKind.End => writer.Write("RTRIM(").Write(operand).Write(')'),
				_ => writer.Write("LTRIM(RTRIM(").Write(operand).Write("))"),
			};
			return;
		}

		_ = kind switch
		{
			SqlTrimKind.Start => writer.Write("LTRIM(").Write(operand).Write(", ").Write(set).Write(')'),
			SqlTrimKind.End => writer.Write("RTRIM(").Write(operand).Write(", ").Write(set).Write(')'),
			_ => writer.Write("TRIM(").Write(set).Write(" FROM ").Write(operand).Write(')'),
		};
	}

	/// <summary>
	/// Writes <see cref="string.Contains(string)"/>, <see cref="string.StartsWith(string)"/> or
	/// <see cref="string.EndsWith(string)"/>, with the <see cref="StringComparison"/> the call passed, if any.
	/// <paramref name="pattern"/> is a parameter holding the text escaped with <see cref="EscapeLikePattern"/> and wrapped in
	/// <c>%</c> as <paramref name="kind"/> requires; <paramref name="value"/> is a parameter holding the raw text, for a
	/// dialect that does not use <c>LIKE</c>. Write one of the two: a parameter is declared only when written.
	/// </summary>
	public virtual void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (IsCaseInsensitive(comparison))
		{
			writer.Write("(LOWER(").Write(operand).Write(") LIKE LOWER(").Write(pattern).Write("))");
		}
		else
		{
			writer.Write('(').Write(operand).Write(" LIKE ").Write(pattern).Write(')');
		}
	}

	/// <summary>Escapes the <c>LIKE</c> wildcards of a text matched literally. Default: none; every built-in overrides it.</summary>
	/// <param name="value">The raw text.</param>
	/// <returns>The escaped text.</returns>
	public virtual string EscapeLikePattern(string value) => value;

	/// <summary>
	/// Writes a date component. <see cref="SqlDatePart.DayOfWeek"/> must match <see cref="DayOfWeek"/> (0 = Sunday); the
	/// default uses <c>@@DATEFIRST</c> so that it does not depend on the session's <c>SET DATEFIRST</c>.
	/// </summary>
	public virtual void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		_ = part switch
		{
			SqlDatePart.DayOfWeek => writer.Write("((DATEPART(weekday, ").Write(operand).Write(") + @@DATEFIRST - 1) % 7)"),
			SqlDatePart.DayOfYear => writer.Write("DATEPART(dayofyear, ").Write(operand).Write(')'),
			SqlDatePart.Quarter => writer.Write("DATEPART(quarter, ").Write(operand).Write(')'),
			_ => writer.Write("DATEPART(").Write(part.ToString().ToUpperInvariant()).Write(", ").Write(operand).Write(')'),
		};
	}

	/// <summary>Writes the truncation of a date to midnight (<see cref="DateTime.Date"/>). Default: <c>CAST(x AS date)</c>.</summary>
	public virtual void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CAST(").Write(operand).Write(" AS date)");
	}

	/// <summary>Writes the addition of <paramref name="amount"/> units to a date. Default: <c>DATEADD</c>.</summary>
	public virtual void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("DATEADD(").Write(interval.ToString().ToUpperInvariant()).Write(", ").Write(amount).Write(", ").Write(operand).Write(')');
	}

	/// <summary>
	/// Writes a <see cref="Math"/> method with its C# meaning: <c>Abs</c>, <c>Ceiling</c>, <c>Floor</c>, <c>Round</c>
	/// (always with its precision argument), <c>Sqrt</c>, <c>Pow</c>, <c>Exp</c>, <c>Log</c> (natural), <c>Log10</c>, <c>Sign</c>.
	/// </summary>
	public virtual void WriteMathFunction(SqlWriter writer, string methodName, IReadOnlyList<SqlFragment> arguments)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(arguments);
		string function = methodName switch
		{
			"Abs" => "ABS",
			"Ceiling" => "CEILING",
			"Floor" => "FLOOR",
			"Round" => "ROUND",
			"Sqrt" => "SQRT",
			"Pow" => "POWER",
			"Exp" => "EXP",
			"Log" => "LOG",
			"Log10" => "LOG10",
			"Sign" => "SIGN",
			_ => throw new NotSupportedException($"Math.{methodName} is not supported."),
		};

		writer.Write(function).Write('(');
		for (int i = 0; i < arguments.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			writer.Write(arguments[i]);
		}

		writer.Write(')');
	}

	/// <summary>Writes the remainder operator. Default: <c>(a % b)</c>.</summary>
	public virtual void WriteModulo(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write('(').Write(left).Write(" % ").Write(right).Write(')');
	}

	/// <summary>Writes a bitwise operator on integers (as <c>[Flags]</c> enums use). Default: <c>&amp;</c>, <c>|</c>, <c>^</c>.</summary>
	public virtual void WriteBitwise(SqlWriter writer, SqlBitwiseKind kind, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		string op = kind switch
		{
			SqlBitwiseKind.And => " & ",
			SqlBitwiseKind.Or => " | ",
			_ => " ^ ",
		};
		writer.Write('(').Write(left).Write(op).Write(right).Write(')');
	}

	/// <summary>
	/// Writes a set-membership test of <paramref name="column"/>. Default: <c>IN</c> lists
	/// (<see cref="SqlWriter.WriteInLists"/>) of at most <see cref="InClauseBatchSize"/> values; a table-valued or array
	/// parameter that the query required throws.
	/// </summary>
	public virtual void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet set, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(set);
		ArgumentNullException.ThrowIfNull(options);
		if (set.RequireProviderBinding)
		{
			throw new NotSupportedException(
				$"Table-valued and array parameters are not supported for dialect '{Dialect}'. Use a plain " +
				$"Contains or SqlFunctions.In, which is batched into IN lists of {MaxInClauseValues} values, " +
				"or stage the values in a temporary table.");
		}

		writer.WriteInLists(column, set, InClauseBatchSize(options));
	}

	/// <summary>Escapes a single-quoted string literal. Default: doubles the quote.</summary>
	/// <param name="value">The text.</param>
	/// <returns>The escaped text.</returns>
	public virtual string EscapeStringLiteral(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value.Replace("'", "''", StringComparison.Ordinal);
	}

	/// <summary>Gets the size of one <c>IN</c> list: <see cref="MaxInClauseValues"/>, lowered by <see cref="DataSqlBuilderOptions.InClauseBatchSize"/>.</summary>
	protected int InClauseBatchSize(DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);
		return Math.Min(MaxInClauseValues, options.InClauseBatchSize ?? int.MaxValue);
	}

	/// <summary>Returns whether a <see cref="StringComparison"/> ignores case.</summary>
	protected static bool IsCaseInsensitive(StringComparison? comparison) =>
		comparison is StringComparison.OrdinalIgnoreCase
			or StringComparison.CurrentCultureIgnoreCase
			or StringComparison.InvariantCultureIgnoreCase;
}
```

  `SqlDialectDefinition.cs` needs no `using System.Globalization;` unless used. Remove it if the analyzer flags it.

- [ ] **Step 4: Write the five built-ins.** Each is `public class XxxDialect : SqlDialectDefinition` with a public
  parameterless constructor and XML docs on every member. The bodies transcribe today's overrides.

  **`SqlServerDialect`:** `Dialect => SqlDialect.SqlServer`, `ParameterPrefix => "@"`, `LimitKeyword => "TOP"`,
  `LimitBeforeColumns => true`, `MaxInClauseValues => 2000`, and:

```csharp
	public override string QuoteIdentifier(string identifier)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

		// Remove any existing brackets, then escape a closing bracket inside the name so the identifier cannot end early:
		// [a]]b] is the identifier a]b.
		identifier = identifier.Trim('[', ']').Replace("]", "]]", StringComparison.Ordinal);
		return $"[{identifier}]";
	}

	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);

		// A limit without an offset is TOP, written before the columns. OFFSET/FETCH requires an ORDER BY.
		if (skip is not SqlFragment offset)
		{
			return;
		}

		if (!hasOrderBy)
		{
			writer.Write(" ORDER BY (SELECT NULL)");
		}

		writer.Write(" OFFSET ").Write(offset).Write(" ROWS");
		if (take is SqlFragment fetch)
		{
			writer.Write(" FETCH NEXT ").Write(fetch).Write(" ROWS ONLY");
		}
	}

	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (comparison == StringComparison.Ordinal)
		{
			writer.Write('(').Write(operand).Write(" COLLATE Latin1_General_100_BIN2 LIKE ").Write(pattern).Write(')');
			return;
		}

		base.WriteLike(writer, kind, comparison, operand, pattern, value);
	}

	public override string EscapeLikePattern(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value
			.Replace("[", "[[]", StringComparison.Ordinal)
			.Replace("%", "[%]", StringComparison.Ordinal)
			.Replace("_", "[_]", StringComparison.Ordinal);
	}

	public override void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet set, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(set);
		ArgumentNullException.ThrowIfNull(options);

		string? resolved = set.TableTypeName;
		if (resolved is null && options.UseCollectionParameters && set.Values.Count >= options.CollectionParameterThreshold)
		{
			_ = options.TableTypeNames.TryGetValue(NormalizeElementType(set.ElementType), out resolved);
		}

		if (resolved is null)
		{
			if (set.RequireProviderBinding)
			{
				throw new NotSupportedException(
					"A table-valued parameter requires a user-defined table type name. Pass one to " +
					$"SqlFunctions.InTable, or register one for '{NormalizeElementType(set.ElementType)}' in " +
					"DataSqlBuilderOptions.TableTypeNames. SqlFunctions.InArray has no SQL Server equivalent.");
			}

			writer.WriteInLists(column, set, InClauseBatchSize(options));
			return;
		}

		// SELECT * rather than a named column: the inner column name belongs to the user-defined table type, and
		// table-valued parameter columns bind by ordinal anyway.
		writer.Write('(').Write(column).Write(" IN (SELECT * FROM ")
			.WriteParameter(name => new SqlParameter
			{
				Name = name,
				Kind = SqlParameterKind.TableValued,
				TypeName = resolved,
				ElementType = set.ElementType,
				Values = set.Values,
			})
			.Write("))");
	}

	private static Type NormalizeElementType(Type elementType)
	{
		Type type = Nullable.GetUnderlyingType(elementType) ?? elementType;
		return type.IsEnum ? Enum.GetUnderlyingType(type) : type;
	}
```

  (The base's `WriteLike` gives `(LOWER(x) LIKE LOWER(p))` for case-insensitive and `(x LIKE p)` otherwise, as today.)

  **`PostgreSqlDialect`:** `PostgreSql`, `"@"`, `LimitKeyword => "LIMIT"`, `LimitBeforeColumns => false`,
  `TrueLiteral => "TRUE"`, `FalseLiteral => "FALSE"`, `MaxInClauseValues => 10000`,
  `MaxParametersPerCommand => 65535`, `MaxRowsPerInsert => int.MaxValue`, and the overrides below:
  - `QuoteIdentifier`: `identifier.Trim('"').Replace("\"", "\"\"")` wrapped in `"…"` (with the same null/white-space
    guard).
  - `WritePaging`: `take` → `" LIMIT " + take`; `skip` when not `IsZero` → `" OFFSET " + skip`.
  - `WriteBitwise`: `ExclusiveOr` → `(l # r)`, otherwise `base`.
  - `WriteMathFunction`: `"Log"` → `LN(a0)`, otherwise `base`.
  - `WriteLength` → `LENGTH(x)`.
  - `WriteSubstring` → `SUBSTRING(x FROM s)`, or `SUBSTRING(x FROM s FOR l)` when a length is given.
  - `WriteIndexOf` → `(STRPOS(x, s) - 1)`.
  - `WriteTrim`: `Both` without characters → `BTRIM(x)`; `Both` with characters → `BTRIM(x, c)`; otherwise `base`.
  - `WriteDatePart`: `Millisecond` → `(CAST(FLOOR(EXTRACT(MILLISECONDS FROM x)) AS integer) % 1000)`; `Second` →
    `CAST(FLOOR(EXTRACT(SECOND FROM x)) AS integer)`; otherwise `CAST(EXTRACT(F FROM x) AS integer)` with `F` = `DOY`
    (DayOfYear), `DOW` (DayOfWeek), or `part.ToString().ToUpperInvariant()`.
  - `WriteDateTruncate` → `DATE_TRUNC('day', x)`.
  - `WriteDateAdd` → `(x + make_interval(F => v))`. `F` is `years`, `months`, `days`, `hours`, `mins` or `secs`
    (Millisecond → `secs`, any other interval throws `NotSupportedException($"Date interval '{interval}' is not supported.")`).
    `v` is the amount, or `(amount) / 1000.0` for Millisecond.
  - `WriteInsertWithIdentity` → `INSERT INTO t c VALUES v RETURNING id; `.
  - `WriteLike` → `(x ILIKE p)` when case-insensitive, else `(x LIKE p)`.
  - `EscapeLikePattern` escapes backslash, then `%` and `_`, with a backslash.
  - `WriteCollectionMembership`: when `set.RequireProviderBinding || (options.UseCollectionParameters && set.Values.Count >= options.CollectionParameterThreshold)`,
    write `(x = ANY(@pN))`, declaring `new SqlParameter { Name = name, Kind = SqlParameterKind.Array, ElementType = set.ElementType, Values = set.Values }`.
    Otherwise write `writer.WriteInLists(column, set, InClauseBatchSize(options))`.

  **`MySqlDialect`:** `MySql`, `"@"`, `"LIMIT"`, `false`, `MaxInClauseValues => 10000`, `MaxParametersPerCommand => 65535`,
  `MaxRowsPerInsert => int.MaxValue`, and the overrides below:
  - `QuoteIdentifier`: backticks, with inner backticks doubled.
  - `WritePaging`: when either is set, `take` → `" LIMIT " + take`; otherwise, when `skip` is set, `" LIMIT 18446744073709551615"`.
    Then `skip` when not `IsZero` → `" OFFSET " + skip`.
  - `WriteConcat` → `CONCAT_WS('', l, r)`.
  - `WriteLength` → `CHAR_LENGTH(x)`.
  - `WriteIndexOf` → `(LOCATE(s, x) - 1)`.
  - `WriteTrim`: `Both` without characters → `TRIM(x)`. With characters, `count != 1` throws
    `NotSupportedException("MySQL trims a single character only: trimming a set of characters has no exact translation.")`;
    otherwise `TRIM(BOTH c FROM x)`, `TRIM(LEADING c FROM x)`, `TRIM(TRAILING c FROM x)`. `Start`/`End` without
    characters → `base`.
  - `EscapeStringLiteral` doubles the backslash, then the quote.
  - `WriteDatePart` → `YEAR(x)`, `MONTH(x)`, `DAYOFMONTH(x)`, `HOUR(x)`, `MINUTE(x)`, `SECOND(x)`,
    `(MICROSECOND(x) DIV 1000)`, `DAYOFYEAR(x)`, `(DAYOFWEEK(x) - 1)`, `QUARTER(x)`; any other part throws
    `NotSupportedException($"Date part '{part}' is not supported.")`.
  - `WriteDateTruncate` → `DATE(x)`.
  - `WriteDateAdd` → `DATE_ADD(x, INTERVAL v U)`. `U` is `YEAR`, `MONTH`, `DAY`, `HOUR`, `MINUTE` or `SECOND`, or
    `MICROSECOND` with `v = (amount) * 1000` for Millisecond.
  - `WriteInsertWithIdentity` → `INSERT INTO t c VALUES v; SELECT LAST_INSERT_ID();`.
  - `WriteLike`: `Ordinal` → `(x COLLATE utf8mb4_bin LIKE p)`, otherwise `base`.
  - `EscapeLikePattern`: backslash style, as in PostgreSQL.

  **`OracleDialect`:** `Oracle`, `":"`, `LimitKeyword => "FETCH FIRST"`, `false`, `MaxInClauseValues => 1000`,
  `MaxParametersPerCommand => 1000`, `MaxRowsPerInsert => int.MaxValue`, `ExistsFromClause => " FROM DUAL"`,
  `EmptyStringIsNull => true`, and the overrides below:
  - `QuoteIdentifier`: `"…"`, with inner quotes doubled.
  - `WritePaging`: when either is set: without an ORDER BY, `" ORDER BY NULL"`. Then `skip` set and not `IsZero` →
    `" OFFSET " + skip + " ROWS"`; otherwise, when `take` is set, `" OFFSET 0 ROWS"`. Then `take` →
    `" FETCH NEXT " + take + " ROWS ONLY"`.
  - `WriteBitwise`: And → `BITAND(l, r)`, Or → `(l + r - BITAND(l, r))`, ExclusiveOr → `BITXOR(l, r)`.
  - `WriteConcat` → `(l || r)`.
  - `WriteModulo` → `MOD(l, r)`.
  - `WriteMathFunction`: `Ceiling` → `CEIL(a0)`, `Log` → `LN(a0)`, `Log10` → `LOG(10, a0)`, otherwise `base`.
  - `WriteLength` → `LENGTH(x)`.
  - `WriteSubstring` → `SUBSTR(x, s)` or `SUBSTR(x, s, l)`.
  - `WriteIndexOf` → `(INSTR(x, s) - 1)`.
  - `WriteTrim`: `Both` without characters → `TRIM(x)`; `Both` with characters → `LTRIM(RTRIM(x, c), c)`; otherwise
    `base`.
  - `WriteDatePart` → `EXTRACT(YEAR FROM x)`, `EXTRACT(MONTH FROM x)`, `EXTRACT(DAY FROM x)`,
    `EXTRACT(HOUR FROM CAST(x AS TIMESTAMP))`, `EXTRACT(MINUTE FROM CAST(x AS TIMESTAMP))`,
    `FLOOR(EXTRACT(SECOND FROM CAST(x AS TIMESTAMP)))`, `FLOOR(MOD(EXTRACT(SECOND FROM CAST(x AS TIMESTAMP)), 1) * 1000)`,
    `TO_NUMBER(TO_CHAR(x, 'DDD'))`, `MOD(TRUNC(x) - DATE '1970-01-04', 7)`, `TO_NUMBER(TO_CHAR(x, 'Q'))`; any other part
    throws.
  - `WriteDateTruncate` → `TRUNC(x)`.
  - `WriteDateAdd` → `ADD_MONTHS(x, (a) * 12)`, `ADD_MONTHS(x, a)`, `(x + NUMTODSINTERVAL(a, 'DAY'|'HOUR'|'MINUTE'|'SECOND'))`,
    or for Millisecond `(x + NUMTODSINTERVAL((a) / 1000.0, 'SECOND'))`.
  - `WriteInsertWithIdentity` → `INSERT INTO t c VALUES v RETURNING id INTO ` followed by
    `WriteParameter(name => new SqlParameter { Name = name, Direction = ParameterDirection.Output, Type = insert.IdentityType })`.
  - `WriteInsertBatch` → `INSERT ALL ` + each row as `INTO t c VALUES row`, joined by `" "`, then `" SELECT 1 FROM DUAL"`.
  - `WriteLike` → `(UPPER(x) LIKE UPPER(p) ESCAPE '\')` when case-insensitive, else `(x LIKE p ESCAPE '\')` (C#
    `" ESCAPE '\\')"`).
  - `EscapeLikePattern`: backslash style.

  **`SqliteDialect`:** `SQLite`, `"@"`, `"LIMIT"`, `false`, `MaxInClauseValues => 900`, `MaxParametersPerCommand => 999`,
  `MaxRowsPerInsert => int.MaxValue`, `SupportsRightAndFullJoins => false`, and the overrides below:
  - `QuoteIdentifier`: `"…"`, with inner quotes doubled.
  - `WritePaging`: `take` → `" LIMIT " + take`, then `skip` → `" OFFSET " + skip`; `skip` alone →
    `" LIMIT -1 OFFSET " + skip`.
  - `WriteConcat` → `(COALESCE(l, '') || COALESCE(r, ''))`.
  - `WriteMathFunction`: `Log` → `LN(a0)`, otherwise `base`.
  - `WriteLength` → `LENGTH(x)`.
  - `WriteSubstring` → `SUBSTR(x, s)` or `SUBSTR(x, s, l)`.
  - `WriteIndexOf` → `(INSTR(x, s) - 1)`.
  - `WriteTrim`: `Both` without characters → `TRIM(x)`; with characters → `trim(x, c)`, `ltrim(x, c)`, `rtrim(x, c)`;
    `Start`/`End` without characters → `base`.
  - `WriteDatePart`: Millisecond →
    `CAST(ROUND((julianday(x) - CAST(julianday(x) AS INTEGER)) * 86400000) % 1000 AS INTEGER)`; Quarter →
    `((CAST(strftime('%m', x) AS INTEGER) + 2) / 3)`; otherwise `CAST(strftime('F', x) AS INTEGER)` with `F` = `%Y` `%m`
    `%d` `%H` `%M` `%S` `%j` `%w`; any other part throws.
  - `WriteDateTruncate` → `datetime(date(x))`.
  - `WriteDateAdd` → `datetime(x, CAST(v AS TEXT) || ' U')`. `U` is `years`, `months`, `days`, `hours`, `minutes` or
    `seconds`; for Millisecond, `U` is `seconds` and `v = (a) / 1000.0`.
  - `WriteInsertWithIdentity` → `INSERT INTO t c VALUES v RETURNING id; `.
  - `WriteLike`: case-insensitive → `(x LIKE p ESCAPE '\')` (SQLite's LIKE ignores ASCII case). Otherwise, since the
    default collation is binary and LIKE would ignore case: Contains → `(instr(x, v) > 0)`; StartsWith →
    `(substr(x, 1, length(v)) = v)`; EndsWith → `(length(v) = 0 OR substr(x, -length(v)) = v)`.
  - `EscapeLikePattern`: backslash style.

  Carry each explanatory comment of today's override over to its hook.

- [ ] **Step 5: Write the definition tests.** `SqlDialectDefinitionTests.cs`. Each test writes a hook into a test writer
  over literal fragments (`Writers.Literal`) and asserts the exact text. Expected strings are copied from today's
  overrides:
  - `SharedInstances_AreTheBuiltIns`: `Assert.IsType<SqlServerDialect>(SqlDialectDefinition.SqlServer)`, and the same for
    the other four; `Assert.Same(SqlDialectDefinition.Oracle, SqlDialectDefinition.Oracle)`.
  - `Data_MatchesTodaysBuilders` (theory over the five): `ParameterPrefix`, `MaxParametersPerCommand`, `MaxRowsPerInsert`,
    `MaxInClauseValues`, `TrueLiteral`, `ExistsFromClause`, `SupportsRightAndFullJoins`, `EmptyStringIsNull` equal the
    values in Step 4.
  - `Paging` (theory: dialect, skip, take, hasOrderBy, expected), with `null` meaning not set and `"0"`/`"20"`/`"@p1"`
    literals:
    Ms (`"20"`, `"10"`, false) → `" ORDER BY (SELECT NULL) OFFSET 20 ROWS FETCH NEXT 10 ROWS ONLY"`;
    Ms (null, `"10"`, true) → `""`;
    Postgre (`"0"`, `"10"`, false) → `" LIMIT 10"`;
    My (`"20"`, null, false) → `" LIMIT 18446744073709551615 OFFSET 20"`;
    Oracle (null, `"10"`, false) → `" ORDER BY NULL OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY"`;
    Oracle (`"0"`, null, true) → `""`;
    Oracle (`"0"`, null, false) → `" ORDER BY NULL"`;
    Lite (`"20"`, null, false) → `" LIMIT -1 OFFSET 20"`;
    Lite (`"@p1"`, `"@p0"`, true) → `" LIMIT @p0 OFFSET @p1"`.
  - `Trim` (theory): Ms Both ws → `LTRIM(RTRIM(x))`; Ms Both chars → `TRIM(c FROM x)`; Postgre Both chars →
    `BTRIM(x, c)`; My End chars count 1 → `TRIM(TRAILING c FROM x)`; Oracle Both chars → `LTRIM(RTRIM(x, c), c)`; Lite
    Start chars → `ltrim(x, c)`; Lite Start ws → `LTRIM(x)`.
  - `MySqlTrim_OfASet_Throws`: count 2 → `NotSupportedException`.
  - `Like` (theory over dialect × comparison × kind): Ms Ordinal → `(x COLLATE Latin1_General_100_BIN2 LIKE p)`; Ms
    OrdinalIgnoreCase → `(LOWER(x) LIKE LOWER(p))`; Postgre OrdinalIgnoreCase → `(x ILIKE p)`; My Ordinal →
    `(x COLLATE utf8mb4_bin LIKE p)`; Oracle none → `(x LIKE p ESCAPE '\')`; Lite none StartsWith →
    `(substr(x, 1, length(v)) = v)`; Lite none EndsWith → `(length(v) = 0 OR substr(x, -length(v)) = v)`; Lite
    OrdinalIgnoreCase Contains → `(x LIKE p ESCAPE '\')`.
  - `EscapeLikePattern`: Ms `"a[b%_"` → `"a[[]b[%][_]"`; Postgre `@"a\b%_"` → `@"a\\b\%\_"`.
  - `InsertWithIdentity` (theory, literal parts `t`, `(c)`, `(v)`, `id`): Ms → `INSERT INTO t (c) OUTPUT INSERTED.id VALUES (v); `;
    Postgre and Lite → `INSERT INTO t (c) VALUES (v) RETURNING id; `; My →
    `INSERT INTO t (c) VALUES (v); SELECT LAST_INSERT_ID();`; Oracle → `INSERT INTO t (c) VALUES (v) RETURNING id INTO :p0`
    with one Output parameter of type `int`.
  - `CustomDefinitionWithoutIdentityOverride_Throws`: a test class `NoIdentityDialect : SqlDialectDefinition` whose
    `Dialect` is `SqlDialect.MySql` throws `NotSupportedException` from `WriteInsertWithIdentity`.
  - `OracleInsertBatch_IsInsertAll`: rows `["(a)", "(b)"]` → `INSERT ALL INTO t (c) VALUES (a) INTO t (c) VALUES (b) SELECT 1 FROM DUAL`.
  - `CollectionMembership`: build a `SqlValueSet` through its internal constructor (reflection) with three ints and a
    `createParameter` of `(n, v) => new SqlParameter { Name = n, Value = v }`, over column literal `"c"`:
    Ms with `TableTypeNames[typeof(int)] = "dbo.IntList"` and threshold 3 → `(c IN (SELECT * FROM @p0))` with one
    TableValued parameter; Postgre with threshold 3 → `(c = ANY(@p0))`; Lite → `(c IN (@p0, @p1, @p2))`; Lite with
    `RequireProviderBinding` → `NotSupportedException`.

  Run `green.sh "FullyQualifiedName~SqlDialectDefinitionTests|FullyQualifiedName~SqlWriterTests"`. Expected: PASS.

- [ ] **Step 6: Public API.** Run the snapshot test, review `Xpandables.Data.received.txt` (additions only: the new
  types), copy it over the approved file. Run `green.sh` in full. Expected: PASS, 0 warnings.
- [ ] **Step 7: Commit:** "Add the SQL writer and the public dialect definitions (System.Data review D3b)".

### Task 3: `DataSqlBuilder` — one translator on the definitions

**Files:**
- Create: `System.Data/DataSqlBuilder.cs` (public surface and statements), `System.Data/DataSqlBuilder.Bindings.cs`
  (`TableBinding`, `ColumnBinding`, parameter and join bindings, columns, table names),
  `System.Data/DataSqlBuilder.Expressions.cs` (expression dispatch, binary, logical, unary, member, conditional,
  constants, null semantics), `System.Data/DataSqlBuilder.Methods.cs` (method calls: strings, dates, math, sets,
  `SqlFunctions` markers), `System.Data/DataSqlBuilder.Values.cs` (constant evaluation, value extraction, parameter
  creation, argument slots)
- Delete: `System.Data/DataSqlBuilderBase.cs`
- Modify: `System.Data/MsDataSqlBuilder.cs`, `PostgreDataSqlBuilder.cs`, `MyDataSqlBuilder.cs`, `OracleDataSqlBuilder.cs`,
  `LiteDataSqlBuilder.cs` (thin subclasses), `System.Data/DataQuerySource.cs` (`Render`), `System.Data/DataRepository.cs`
  (the two `DataSqlBuilderBase` casts), `System.Data/GlobalSuppressions.cs` (the `_columnMappingsCache` target),
  `System.Data/SqlFunctions.cs` and `System.Data/DataSqlBuilderOptions.cs` (doc crefs)
- Test: `System.Data.Tests/DataSqlBuilderArchitectureTests.cs` (new),
  `System.Data.Tests/DataSqlBuilderMetadataTests.cs` (remove `CodeIdentityBuilder` and
  `IsDatabaseGeneratedIdentity_ReadsTheColumnMetadata`), `System.Data.Tests/NativeAotReadinessTests.cs`
  (`DataSqlBuilderBase` → `DataSqlBuilder`), `System.Data.Tests/SqlBuilderStatementShapeTests.cs` (return type
  `DataSqlBuilder`), the public-API snapshot
- Integration: `System.Data.IntegrationTests` unchanged; run it.

**Interfaces — Consumes:** Task 2's types. **Produces:**

```csharp
public class DataSqlBuilder : IDataSqlBuilder
{
	public DataSqlBuilder(SqlDialectDefinition definition, DataSqlBuilderOptions? options = null);
	public SqlDialectDefinition Definition { get; }
	public DataSqlBuilderOptions Options { get; }
	public SqlDialect Dialect { get; }                 // Definition.Dialect
	public string ParameterPrefix { get; }             // Definition.ParameterPrefix
	public int MaxParametersPerCommand { get; }        // Definition.MaxParametersPerCommand
	public int MaxRowsPerInsert { get; }               // Definition.MaxRowsPerInsert
	public string QuoteIdentifier(string identifier);  // Definition.QuoteIdentifier
	public IReadOnlyDictionary<string, string> GetColumnMappings<TEntity>() where TEntity : class;
	public string GetTableName<TEntity>() where TEntity : class;
	// IDataSqlBuilder: BuildSelect (2), BuildExists, BuildCount, BuildInsert, BuildInsertWithIdentity, BuildInsertBatch,
	// BuildUpdate, BuildDelete, BuildUpdateByKey, BuildDeleteByKey — none virtual
	internal const string TotalCountColumn = "xpandables_total_count";
	internal SqlQueryResult BuildSelectWithTotal<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class;
	internal IEnumerable<SqlQueryResult> BuildInsertBatches<TEntity>(IReadOnlyList<TEntity> entities) where TEntity : class;
	internal void WriteSelectInto<TEntity, TResult>(IDataQuery<TEntity, TResult> query, SqlWriter writer) where TEntity : class;
	internal string AddSourceParameter(object? value, SqlWriter writer);
}

public sealed class MsDataSqlBuilder : DataSqlBuilder
{
	public MsDataSqlBuilder() : this(null) { }
	public MsDataSqlBuilder(DataSqlBuilderOptions? options) : base(SqlDialectDefinition.SqlServer, options) { }
}
// PostgreDataSqlBuilder (PostgreSql), MyDataSqlBuilder (MySql), OracleDataSqlBuilder (Oracle), LiteDataSqlBuilder (Sqlite): same pattern

// DataQuerySource
internal abstract void Render(DataSqlBuilder builder, SqlWriter writer);
```

- [ ] **Step 1: Write the failing architecture tests.** `DataSqlBuilderArchitectureTests.cs`:
  - `DataSqlBuilder_HasNoOverridableOrProtectedMember`: for every method (including property accessors) of
    `typeof(DataSqlBuilder)`, found with `BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly`:
    `Assert.False(m.IsVirtual && !m.IsFinal, m.Name)`, `Assert.False(m.IsAbstract, m.Name)`,
    `Assert.False(m.IsFamily || m.IsFamilyOrAssembly || m.IsFamilyAndAssembly, m.Name)`. The same checks run on its
    constructors, for protected only.
  - `NamedBuilders_UseTheSharedDefinitions` (theory): `Assert.Same(SqlDialectDefinition.SqlServer, new MsDataSqlBuilder().Definition)`,
    and the same for the other four; `Assert.IsAssignableFrom<DataSqlBuilder>(new LiteDataSqlBuilder())`.
  - `CustomDialect_OverridesOneHookAndOneDatum`: a class defined in the test file,

```csharp
private sealed class PipeDialect : SqliteDialect
{
	public override int MaxInClauseValues => 2;

	public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("PIPE(").Write(left).Write(", ").Write(right).Write(')');
	}
}
```

    With `ids = [1, 2, 3]`, `new DataSqlBuilder(new PipeDialect()).BuildSelect(DataQuery.For<GoldenOrder>().Where(o => o.Name + o.Note == "x" && ids.Contains(o.Id)).Select(o => o.Id))`
    gives SQL containing `(PIPE(t0."Name", t0."Note") = @p0)` and `((t0."Id" IN (@p1, @p2)) OR (t0."Id" IN (@p3)))`,
    and `Dialect == SqlDialect.SQLite`.
  - `DerivedDialectWithoutOverrides_MatchesTheBuiltIn` (theory over the five dialects): define in the test file
    `DerivedSqlServer : SqlServerDialect { }`, and one for each of the other four. Then
    `SqlGoldenTests.AssertMatchesApproved(dialect, SqlGoldenTests.Render(options => new DataSqlBuilder(new Derived…(), options)))`.
  - `OrChain_IsWrittenOnce` and `NestedConcat_IsWrittenOnce`: run on `new Thread(body, maxStackSize: 256 * 1024 * 1024)`
    (start, join, rethrow any exception captured in the thread). The OR chain: 10,000 `Expression.Equal(o.Quantity, Constant(i))`
    terms folded with `Expression.OrElse` into a `Where` lambda. The concat:
    `Expression.Add(acc, Expression.Constant("a"), typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)]))`
    10,000 deep from `o.Name`, compared with `"x"`. For each, read `Writers.Appended()` before and after
    `new LiteDataSqlBuilder().BuildSelect(query)` on that thread, and assert
    `Assert.InRange(after - before, sql.Length, 2L * sql.Length)`.
  - `RightJoin_OnSqlite_Throws`: `NotSupportedException` with message
    `"SQLite does not support 'Right' joins. Use INNER JOIN, LEFT JOIN, or CROSS JOIN instead."`.

  Run `green.sh "FullyQualifiedName~DataSqlBuilderArchitectureTests"`. Expected: compile failure (no `DataSqlBuilder`).

- [ ] **Step 2: Port the translator.** Create the five `DataSqlBuilder*.cs` files from `DataSqlBuilderBase.cs`, member
  by member, with these rules:
  - **R1.** Every `string TranslateX(…, List<SqlParameter> parameters, …)` becomes a private
    `void WriteX(SqlWriter w, …)` that writes its text where it used to return it. Each `$"a{x}b{y}c"` becomes
    `w.Write("a")…Write("b")…Write("c")`, in the same order.
  - **R2.** A sub-translation that was interpolated once, at the place where it was translated, is written directly:
    `WriteExpression(w, e, bindings)`.
  - **R3.** A sub-translation that is passed to a hook, used twice, or placed after text written later becomes a
    fragment:

```csharp
private SqlFragment Fragment(SqlWriter w, Expression expression, Bindings bindings, ColumnBinding? target = null) =>
	w.Defer(x => WriteExpression(x, expression, bindings, target));

private SqlFragment BooleanFragment(SqlWriter w, Expression expression, Bindings bindings) =>
	w.Defer(x => WriteBooleanOperand(x, expression, bindings));
```

    Here `using Bindings = System.Collections.Generic.IReadOnlyDictionary<System.Linq.Expressions.ParameterExpression, System.Data.TableBinding>;`
    sits at the top of each partial file.
  - **R4.** Text tests on translated output become expression tests or span tests. `x == "NULL"` becomes
    `IsNullConstant(expr)`:

```csharp
private static bool IsNullConstant(Expression expression) =>
	!DataQueryArgs.TryGetSlot(expression, out _, out _) && TryEvaluateConstant(expression, out object? value) && value is null;
```

    `x == "(1 = 1)"` / `"(1 = 0)"` becomes `w.SpanEquals(start, AlwaysTrue)` on the text just written, where
    `private const string AlwaysTrue = "(1 = 1)", AlwaysFalse = "(1 = 0)";`.
  - **R5.** Parameters: `NextParameterName` + `parameters.Add(p)` + `$"{ParameterPrefix}{name}"` becomes
    `w.WriteParameter(name => …)`, or `w.ParameterReference(…)` where the placeholder is written later (INSERT rows,
    paging, `TOP`, raw sources). `CreateSqlParameter(string name, object? value, ColumnBinding? column)` stays as an
    instance method and keeps its body.
  - **R6.** Each dialect override site calls the definition hook with fragments. `TranslateConcat(l, r)` →
    `Definition.WriteConcat(w, l, r)`. `TranslateModulo` → `WriteModulo`. `TranslateBitwiseAnd/Or/Xor` →
    `WriteBitwise(w, SqlBitwiseKind.And|Or|ExclusiveOr, l, r)`. `TranslateMathFunction` → `WriteMathFunction`.
    `TranslateStringLength` → `WriteLength`. `TranslateSubstring` → `WriteSubstring`. `TranslateIndexOf` → `WriteIndexOf`.
    `TranslateTrim*` → `WriteTrim(kind, …)`. `TranslateDatePart/DateTruncate/DateAdd` → `WriteDatePart/…`.
    `TranslateInCollection` → `WriteCollectionMembership`. `TranslateString{Contains,StartsWith,EndsWith}` →
    `WriteStringMatch` (below). `AppendPaging` → `WritePaging`. `BuildInsertWithIdentity` → `WriteInsertWithIdentity`.
    `RenderInsertBatch` → `WriteInsertBatch`. `EscapeStringLiteral` → `Definition.EscapeStringLiteral`. `MaxInClauseValues`,
    `LimitKeyword`, `LimitBeforeColumns`, `TrueBooleanLiteral`/`FalseBooleanLiteral`, `ExistsFromClause` →
    `Definition.…`. The `AppendJoins` SQLite override → the `SupportsRightAndFullJoins` check, with message
    `$"{Definition.Dialect} does not support '{joinType}' joins. Use INNER JOIN, LEFT JOIN, or CROSS JOIN instead."`,
    checked for every join before any is written.
  - **R7.** Every member becomes `private` or `internal`, non-virtual. `TableBinding` and `ColumnBinding` become
    `internal sealed record`s at namespace level. `IsDatabaseGeneratedIdentity` becomes the private
    `column.Generation == DataColumnGeneration.Identity`. The `ColumnBinding.IsNullable` doc points to
    `DataSqlBuilderOptions.UseRelationalNullSemantics` until Task 4 renames it.
  - **R8.** The static caches, `ParameterMarker`, `TryEvaluateConstant`, `TryReadWithoutCompiling`,
    `ExtractConstantValue`, `ExtractValueFromMemberExpression`, `ExtractCollectionValues`, `UnwrapToColumnAccess` and
    `NameDerivedColumns` move unchanged (made private).

  The members whose shape changes beyond R1–R6:

```csharp
// DataSqlBuilder.cs — statements
public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
	where TEntity : class
{
	ArgumentNullException.ThrowIfNull(query);
	var w = new SqlWriter(Definition.ParameterPrefix);
	WriteSelect(w, query, limit: null, forExists: false, out IReadOnlyList<int>? layout);
	return w.ToResult() with { ProjectionLayout = layout };
}

public SqlQueryResult BuildExists<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
	where TEntity : class
{
	ArgumentNullException.ThrowIfNull(query);
	var w = new SqlWriter(Definition.ParameterPrefix);
	w.Write("SELECT CASE WHEN EXISTS (");
	WriteSelect(w, query, limit: null, forExists: true, out _);
	w.Write(") THEN 1 ELSE 0 END").Write(Definition.ExistsFromClause);
	return w.ToResult();
}

internal void WriteSelectInto<TEntity, TResult>(IDataQuery<TEntity, TResult> query, SqlWriter writer)
	where TEntity : class => WriteSelect(writer, query, limit: null, forExists: false, out _);

private void WriteSelect<TEntity, TResult>(
	SqlWriter w,
	IDataQuery<TEntity, TResult> query,
	int? limit,
	bool forExists,
	out IReadOnlyList<int>? projectionLayout,
	bool withTotal = false)
	where TEntity : class
{
	(int? top, int? take) = MergeLimit(query.Top, query.Take, limit);   // today's merge, moved to a static helper
	List<TableBinding> bindings = BuildTableBindings(query, GetColumnBindingsForType(typeof(TEntity)));
	Bindings selectorParameters = BuildParameterBindings(query.Selector, bindings);
	projectionLayout = query.SelectorEvaluation == SelectorEvaluation.Client && query.Selector.Parameters.Count > 1
		? ClientProjectionLayout(selectorParameters)
		: null;

	w.Write("SELECT ");
	if (query.IsDistinct)
	{
		w.Write("DISTINCT ");
	}

	bool limitBeforeColumns = Definition.LimitBeforeColumns && (top.HasValue || take.HasValue && !query.Skip.HasValue);
	if (limitBeforeColumns)
	{
		// TOP 10 is valid; TOP @p0 is not: a parameter needs the parenthesized form.
		int value = top ?? take!.Value;
		w.Write(Definition.LimitKeyword).Write(' ');
		_ = DataQueryArgs.TryGetPagingSlot(value, out _, out _)
			? w.Write('(').Write(PagingText(w, value)).Write(')')
			: w.Write(PagingText(w, value));
		w.Write(' ');
	}

	int columnsStart = w.Length;
	WriteSelectColumns(w, query.Selector, selectorParameters, query.SelectorEvaluation);
	w.Write(FormatColumnList(w.Cut(columnsStart)));
	if (withTotal)
	{
		w.Write(", COUNT(*) OVER() AS ").Write(QuoteIdentifier(TotalCountColumn));
	}

	w.Write("\nFROM ");
	WriteFromSource(w, query.Source, GetTableName<TEntity>(), bindings[0].Alias);
	WriteJoins(w, query.Joins, bindings);
	WriteWhere(w, query.Predicate, bindings);
	WriteGroupBy(w, query.GroupBy, bindings);
	if (query.Having is not null)
	{
		w.Write("\nHAVING ");
		WriteBooleanOperand(w, query.Having.Body, BuildParameterBindings(query.Having, bindings));
	}

	// ORDER BY is omitted inside EXISTS when nothing is paged: it cannot change the answer, and SQL Server rejects
	// ORDER BY in a subquery without TOP/OFFSET.
	bool paged = query.Skip.HasValue || take.HasValue || top.HasValue;
	bool hasOrderBy = query.OrderBy.Count > 0 && (!forExists || paged);
	if (hasOrderBy)
	{
		w.Write("\nORDER BY ");
		for (int i = 0; i < query.OrderBy.Count; i++)
		{
			if (i > 0)
			{
				w.Write(", ");
			}

			WriteOrderClause(w, query.OrderBy[i], bindings);
		}
	}

	// Skip is reserved before the fetch, as today, so compiled-query placeholders keep their names. A limit already
	// written before the columns is not passed again: a second placeholder for the same slot would be unreferenced.
	SqlFragment? skip = query.Skip is int s ? w.Literal(PagingText(w, s)) : null;
	SqlFragment? fetch = !limitBeforeColumns && (take ?? top) is int f ? w.Literal(PagingText(w, f)) : null;
	Definition.WritePaging(w, skip, fetch, hasOrderBy);
}

/// <summary>The paging value as SQL: the literal, or the placeholder of the compiled-query slot it marks, declared now.</summary>
private static string PagingText(SqlWriter w, int value) =>
	!DataQueryArgs.TryGetPagingSlot(value, out int slot, out int multiplierSlot)
		? value.ToString(CultureInfo.InvariantCulture)
		: w.ParameterReference(name => new SqlParameter
		{
			Name = name,
			Type = typeof(int),
			ArgumentIndex = slot,
			ArgumentTransform = multiplierSlot < 0 ? null : arguments => DataQueryArgs.ResolvePaging(value, arguments),
		});

private void WriteWhere(SqlWriter w, LambdaExpression? predicate, IReadOnlyList<TableBinding> bindings)
{
	if (predicate is null)
	{
		return;
	}

	int mark = w.Length;
	w.Write("\nWHERE ");
	int start = w.Length;
	WriteBooleanOperand(w, predicate.Body, BuildParameterBindings(predicate, bindings));
	if (w.SpanEquals(start, AlwaysTrue))
	{
		w.Truncate(mark);
	}
}
```

  `BuildCount`, `BuildUpdate` and `BuildDelete` use `WriteWhere` and the same statement structure. In `BuildCount`,
  DISTINCT writes `FormatColumnList(NameDerivedColumns(w.Cut(start)))` after `WriteSelectColumns`. `BuildUpdate` writes
  its SET clauses separated by `",\n    "`. `BuildUpdateByKey`, `BuildDeleteByKey` and `MatchByKey` write into the
  writer in today's order (SET values, then keys, then tokens). INSERT rows use `w.ParameterReference` per value, and
  `RenderInsert` calls `Definition.WriteInsertBatch(w, table, columns, rows)` when there is more than one row.
  `PrepareIdentityInsert(SqlWriter w, TData data)` returns a `SqlIdentityInsert`, and `BuildInsertWithIdentity`
  calls `Definition.WriteInsertWithIdentity(w, insert)`.

```csharp
// DataSqlBuilder.Expressions.cs — logical operators: SQL gives && and & the same meaning (it guarantees no evaluation
// order), so both translate to AND; the same holds for || and |.
private void WriteLogical(SqlWriter w, BinaryExpression binary, Bindings bindings)
{
	bool isAnd = binary.NodeType is ExpressionType.AndAlso or ExpressionType.And;
	string absorbing = isAnd ? AlwaysFalse : AlwaysTrue;
	string neutral = isAnd ? AlwaysTrue : AlwaysFalse;
	var operands = new List<Expression>();
	CollectLogicalOperands(binary, binary.NodeType, operands);

	int mark = w.Length;
	w.Write('(');
	int written = 0;
	foreach (Expression operand in operands)
	{
		if (TryEvaluateConstant(operand, out object? evaluated) && evaluated is bool boolean)
		{
			if (boolean != isAnd)
			{
				w.Truncate(mark);
				w.Write(absorbing);
				return;
			}

			continue;
		}

		int before = w.Length;
		if (written > 0)
		{
			w.Write(isAnd ? " AND " : " OR ");
		}

		int start = w.Length;
		WriteBooleanOperand(w, operand, bindings);
		if (w.SpanEquals(start, absorbing))
		{
			w.Truncate(mark);
			w.Write(absorbing);
			return;
		}

		if (w.SpanEquals(start, neutral))
		{
			w.Truncate(before);
			continue;
		}

		written++;
	}

	switch (written)
	{
		case 0:
			w.Truncate(mark);
			w.Write(neutral);
			break;
		case 1:
			w.RemoveAt(mark, 1);   // a single operand keeps no parentheses of its own, as today
			break;
		default:
			w.Write(')');
			break;
	}
}

private void WriteBinary(SqlWriter w, BinaryExpression binary, Bindings bindings)
{
	if (binary.NodeType == ExpressionType.Coalesce)
	{
		w.Write("COALESCE(");
		WriteExpression(w, binary.Left, bindings);
		w.Write(", ");
		WriteExpression(w, binary.Right, bindings);
		w.Write(')');
		return;
	}

	if (binary.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse
		|| (binary.NodeType is ExpressionType.And or ExpressionType.Or && IsBooleanExpression(binary.Left)))
	{
		WriteLogical(w, binary, bindings);
		return;
	}

	if (binary.NodeType == ExpressionType.ExclusiveOr && IsBooleanExpression(binary.Left))
	{
		// SQL has no portable boolean XOR, and the operands are conditions, not values: (a OR b) AND NOT (a AND b).
		// Each operand is written twice; the second write copies the first, so its parameters are declared once.
		SqlFragment a = BooleanFragment(w, binary.Left, bindings);
		SqlFragment b = BooleanFragment(w, binary.Right, bindings);
		w.Write("((").Write(a).Write(" OR ").Write(b).Write(") AND NOT (").Write(a).Write(" AND ").Write(b).Write("))");
		return;
	}

	if (TryEvaluateConstant(binary, out object? evaluated))
	{
		if (evaluated is bool boolean)
		{
			w.Write(boolean ? AlwaysTrue : AlwaysFalse);
		}
		else
		{
			WriteConstantValue(w, evaluated, null);
		}

		return;
	}

	bool equality = binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual;
	if (equality && (TryWriteEnumNameComparison(w, binary, bindings) || TryWriteBooleanColumnComparison(w, binary, bindings)))
	{
		return;
	}

	string op = BinaryOperator(binary.NodeType);   // today's switch; it throws for an unsupported operator
	ColumnBinding? target = TryGetColumnBinding(binary.Left, bindings);
	SqlFragment left = Fragment(w, binary.Left, bindings);
	SqlFragment right = Fragment(w, binary.Right, bindings, target);

	switch (binary.NodeType)
	{
		case ExpressionType.ExclusiveOr:
			Definition.WriteBitwise(w, SqlBitwiseKind.ExclusiveOr, left, right);
			return;
		case ExpressionType.Add or ExpressionType.AddChecked when binary.Method?.DeclaringType == typeof(string):
			ThrowIfNotConcatenable(binary.Left);
			ThrowIfNotConcatenable(binary.Right);
			Definition.WriteConcat(w, left, right);
			return;
		case ExpressionType.Modulo:
			Definition.WriteModulo(w, left, right);
			return;
		case ExpressionType.And:
			Definition.WriteBitwise(w, SqlBitwiseKind.And, left, right);
			return;
		case ExpressionType.Or:
			Definition.WriteBitwise(w, SqlBitwiseKind.Or, left, right);
			return;
	}

	if (equality && (IsNullConstant(binary.Right) || IsNullConstant(binary.Left)))
	{
		w.Write('(').Write(IsNullConstant(binary.Right) ? left : right)
			.Write(binary.NodeType == ExpressionType.Equal ? " IS NULL)" : " IS NOT NULL)");
		return;
	}

	// A nullable compiled-query argument may be bound to null at execution time; it then compares like a null constant.
	if (equality && IsNullableArgumentSlot(binary.Left) != IsNullableArgumentSlot(binary.Right))
	{
		bool slotOnLeft = IsNullableArgumentSlot(binary.Left);
		WriteNullSafe(w, binary.NodeType, other: slotOnLeft ? right : left, slot: slotOnLeft ? left : right);
		return;
	}

	if (equality && Options.UseRelationalNullSemantics && TryWriteNullAware(w, binary, left, right, bindings))
	{
		return;
	}

	w.Write('(').Write(left).Write(' ').Write(op).Write(' ').Write(right).Write(')');
}
```

  `WriteNullSafe` writes today's texts: `((o = s) OR (o IS NULL AND s IS NULL))` for `==`, and
  `((o <> s) OR (o IS NULL AND s IS NOT NULL) OR (o IS NOT NULL AND s IS NULL))` for `!=`. `TryWriteNullAware` writes
  today's two relational expansions. Each is a sequence of `Write(fragment)` in the order of today's interpolation.

  The other method shapes:
  - `WriteBooleanOperand` writes `AlwaysTrue`/`AlwaysFalse` for a boolean constant, `(@pN = <TrueLiteral>)` for a
    boolean slot, `(<column> = <TrueLiteral>)` for a boolean column, and otherwise `WriteExpression`.
  - **String matching:** one method serves `Contains`, `StartsWith` and `EndsWith`:

```csharp
private void WriteStringMatch(SqlWriter w, MethodCallExpression call, SqlLikeKind kind, Bindings bindings)
{
	(Expression columnExpression, Expression valueExpression) = GetStringMethodOperands(call);
	StringComparison? comparison = ExtractStringComparisonArgument(call);
	SqlFragment operand = Fragment(w, columnExpression, bindings);
	Func<string, string> wrap = kind switch
	{
		SqlLikeKind.StartsWith => text => $"{Definition.EscapeLikePattern(text)}%",
		SqlLikeKind.EndsWith => text => $"%{Definition.EscapeLikePattern(text)}",
		_ => text => $"%{Definition.EscapeLikePattern(text)}%",
	};
	SqlFragment pattern = w.Defer(x => WritePatternParameter(x, valueExpression, wrap));
	SqlFragment value = w.Defer(x => WritePatternParameter(x, valueExpression, static text => text));
	Definition.WriteLike(w, kind, comparison, operand, pattern, value);
}
```

    `WritePatternParameter` is today's `AddPatternParameter`, writing through `w.WriteParameter`. The
    `DataSqlBuilderBase.AddPatternParameter` and `GetStringMethodOperands` defaults were only reached through the dialect
    overrides, which all escape. The core's wrapping above therefore matches every built-in's SQL.
  - **Trim:** `WriteTrimCall(w, call, SqlTrimKind kind, bindings)` extracts the characters as today and calls
    `Definition.WriteTrim(w, kind, Fragment(w, call.Object!, bindings), chars is null ? null : w.Defer(x => x.WriteParameter(n => new SqlParameter { Name = n, Value = chars })), chars?.Length ?? 0)`.
    `IsNullOrWhiteSpace` writes `(c IS NULL OR ` + `WriteTrim(w, Both, c, null, 0)` + ` = '')`, with `c` one fragment
    written twice.
  - **Substring:** `WriteSubstring(w, op, w.Defer(x => { WriteExpression(x, start, bindings); x.Write(" + 1"); }), length is null ? null : Fragment(w, length, bindings))`.
  - **IndexOf:** case-insensitive → operand `w.Defer(x => x.Write("LOWER(").Write(inner).Write(')'))` over an inner
    fragment, and the same for the search.
  - **Concat call:** fold left to right, `acc = w.Defer(x => Definition.WriteConcat(x, previous, next))`, then write
    `acc`, or `''` when there is no operand. Each level is rendered once, inside its parent: linear.
  - **Math:** arguments become fragments; the literal `"0"` precision becomes `w.Literal("0")`.
  - **Sets:** `WriteSetMembership` writes `AlwaysFalse`, `(c IS NULL)`, the membership, or `(<membership> OR c IS NULL)`
    as today. The membership is `Definition.WriteCollectionMembership(w, column, new SqlValueSet(values, elementType, tableTypeName, requireProviderBinding, (n, v) => CreateSqlParameter(n, v, targetColumn)), Options)`,
    where `column` is one fragment. For the `(… OR c IS NULL)` form, write `'('`, the membership, `" OR "`, `column`,
    `" IS NULL)"`.
  - **LIKE marker:** the escape character goes through `Definition.EscapeStringLiteral`.
  - **Sources:** `DataQuerySource.Render(DataSqlBuilder builder, SqlWriter writer)`. `TableSource` writes the quoted
    name. `RawSource` builds `references[i] = builder.AddSourceParameter(arguments[i], writer)` (a
    `ParameterReference`), then writes the formatted text, parenthesized when asked. `QuerySource` writes `'('`, then
    `builder.WriteSelectInto(query, writer)`, then `')'`.

- [ ] **Step 3: Thin the named builders and delete the base.** Each named builder file keeps its XML summary (updated to
  "The SQL Server builder: a <see cref="DataSqlBuilder"/> over <see cref="SqlDialectDefinition.SqlServer"/>.") and
  becomes the two-constructor class from the Interfaces block. Delete `DataSqlBuilderBase.cs`. In `DataRepository.cs`,
  `_sqlBuilder is DataSqlBuilderBase` → `_sqlBuilder is DataSqlBuilder` (both sites; use the pattern variable in
  `QueryPagedAsync` instead of the cast). Fix `GlobalSuppressions.cs` (target `~F:System.Data.DataSqlBuilder._columnMappingsCache`)
  and the crefs.
- [ ] **Step 4: Adapt the tests.** In `DataSqlBuilderMetadataTests`, remove `CodeIdentityBuilder` and its test (the
  identity comes from `[DatabaseGenerated]`, which `insert` in the golden corpus covers). In `NativeAotReadinessTests`,
  change `typeof(DataSqlBuilderBase)` → `typeof(DataSqlBuilder)`. In `SqlBuilderStatementShapeTests.Builder`, change the
  return type to `DataSqlBuilder`.
- [ ] **Step 5: Run.** `green.sh`. Expected: every test passes. In particular `SqlGoldenTests` passes unchanged, and so do
  `DerivedDialectWithoutOverrides_MatchesTheBuiltIn`, the linear tests and `EveryPlaceholder_NamesOneParameter`. On a
  golden mismatch, fix the port, not the approved file: this task changes no SQL. The one tolerated difference is a
  renumbering listed under "Parameter naming" above. It would need a golden case with that shape, and the corpus has
  none; if one appears, stop and record it in the ledger.
- [ ] **Step 6: Public API.** Review the received snapshot: `DataSqlBuilderBase` and `DataQuerySource.Render` are gone;
  `DataSqlBuilder` is added; the named builders derive from it. Approve it.
- [ ] **Step 7: Integration.** Run `integration.sh`. Expected: all pass (61 or more).
- [ ] **Step 8: Commit:** "Translate every dialect with one builder over the dialect definitions; remove DataSqlBuilderBase
  (System.Data review D3b)".

### Task 4: `NullSemantics`, and nullable enum names under C# semantics

**Files:**
- Create: `System.Data/NullSemantics.cs`
- Modify: `System.Data/DataSqlBuilderOptions.cs`, `System.Data/DataSqlBuilder.Expressions.cs`
  (`TryWriteEnumNameComparison`, the `UseRelationalNullSemantics` test), `System.Data/DataSqlBuilder.Bindings.cs`
  (`ColumnBinding` doc), `System.Data.Tests/Golden/GoldenCases.cs` (`CSharpNulls()`), the golden approved files
  (`enum.name.nullable.csharp.*` only), `System.Data.Tests/DataSqlBuilderOptionsTests.cs`,
  `System.Data.Tests/SqlBuilderNullSemanticsTests.cs`, `System.Data.IntegrationTests/DialectTests.cs`,
  `System.Data.IntegrationTests/Support/DatabaseFixture.cs`
- Test: `System.Data.Tests/NullableEnumNameTests.cs` (new)

**Interfaces — Produces:**

```csharp
/// <summary>How <c>==</c> and <c>!=</c> treat NULL.</summary>
public enum NullSemantics
{
	/// <summary>SQL's three-valued logic: <c>a &lt;&gt; b</c> excludes the rows where either side is NULL. The default.</summary>
	Relational = 0,

	/// <summary>C#'s semantics, as Entity Framework Core does by default: comparisons are expanded so that NULL equals NULL and differs from any value.</summary>
	CSharp = 1,
}

// DataSqlBuilderOptions
public NullSemantics NullSemantics { get; set; }   // replaces bool UseRelationalNullSemantics
```

- [ ] **Step 1: Write the failing tests.**
  - `DataSqlBuilderOptionsTests.NullSemantics_DefaultsToRelational`:
    `Assert.Equal(NullSemantics.Relational, new DataSqlBuilderOptions().NullSemantics)`. Rewrite the tests that set
    `UseRelationalNullSemantics = true` to `NullSemantics = NullSemantics.CSharp`, keeping their assertions.
  - `SqlBuilderNullSemanticsTests`: `CreateBuilder(NullSemantics semantics)`. `Disabled_By_Default` becomes
    `Relational_By_Default`. The `Enabled_*` tests use `NullSemantics.CSharp`, with the same assertions.
  - `NullableEnumNameTests` (theory over the five dialects; `Q(dialect, name)` quotes as the dialect does; the prefix is
    `:` on Oracle). The entity is `GoldenOrder`: `Review` is a nullable numeric enum, `Phase` a nullable text enum. The
    builder is `SqlGoldenTests.Create(dialect, new() { NullSemantics = NullSemantics.CSharp })`. The WHERE text of
    `DataQuery.For<GoldenOrder>().Where(p).Select(o => o.Id)`:
    - `o.Review.ToString() == ""` → `(t0.R IS NULL)`, no parameter;
    - `o.Review.ToString() != ""` → `(t0.R IS NOT NULL)`, no parameter;
    - `o.Review.ToString() == "Active"` → `(t0.R = P0)`, parameter value `GoldenStatus.Active`;
    - `o.Review.ToString() != "Active"` → `((t0.R <> P0) OR t0.R IS NULL)`;
    - `o.Phase.ToString() != "Active"` → `((t0.F <> P0) OR t0.F IS NULL)`, parameter value `"Active"`;
    - `o.Review.ToString() != "Nope"` → no WHERE clause (`(1 = 1)` is omitted), as today;

    where `R = Q("Review")`, `F = Q("Phase")` and `P0 = prefix + "p0"`. The same queries with
    `NullSemantics.Relational` give today's text (`WHERE (1 = 0)` for `== ""`, `(t0.R <> P0)` for `!= "Active"`).
  - `NullableEnumNameTests.Sqlite_CSharpSemantics_MatchesLinqToObjects`: create SQLite table
    `Reviews (Id INTEGER PRIMARY KEY, Review INTEGER NULL)` with rows `(1, 1)`, `(2, 2)`, `(3, NULL)`. Use a test record
    `[DataRecord] [Table("Reviews")] public sealed class ReviewRow { public int Id { get; set; } public GoldenStatus? Review { get; set; } }`
    and a repository over `new DataSqlBuilder(SqlDialectDefinition.Sqlite, new() { NullSemantics = NullSemantics.CSharp })`.
    For each predicate of `[r => r.Review.ToString() == "", r => r.Review.ToString() != "", r => r.Review.ToString() == "Active", r => r.Review.ToString() != "Active"]`,
    the ids returned equal those of the same predicate compiled and run over the three in-memory rows: `{3}`, `{1, 2}`,
    `{1}`, `{2, 3}`. Build the repository the way `SqliteDb.Repository<T>` does, with an accessor over the custom builder.
  - `DialectTests.NullableEnumName_CSharpSemantics` (integration, three containers): the same table, created with
    `Db.Ddl.Int` and a nullable int column, and the same four assertions. The repository comes from a new fixture helper
    `public DataRepository<T> Repository<T>(DataSqlBuilderOptions options) where T : class => new(Scope, new DataSqlServiceAccessor(new DataSqlBuilder(((DataSqlBuilder)Builder).Definition, options), Mapper));`.

  Run `green.sh`. Expected: compile failure (`NullSemantics` does not exist).
- [ ] **Step 2: Implement.** In `DataSqlBuilderOptions`, replace the property with `NullSemantics`. Move today's remarks
  to it with the corrected meaning: `Relational` = today's `false`, `CSharp` = today's `true`. Fix the class example to
  `options.NullSemantics = NullSemantics.CSharp;`. In `WriteBinary`, the test becomes
  `Options.NullSemantics == NullSemantics.CSharp`. In `TryWriteEnumNameComparison`, after the name is read, when
  `Nullable.GetUnderlyingType(enumOperand.Type) is not null && Options.NullSemantics == NullSemantics.CSharp`:
  - if `name.Length == 0`, write `(<column> IS NULL)` for `==` and `(<column> IS NOT NULL)` for `!=`;
  - if the name is valid, write `(<column> = <p>)` for `==` and `((<column> <> <p>) OR <column> IS NULL)` for `!=`, with
    `<column>` one fragment.

  Every other case keeps today's path: a nullable enum under `Relational`, a non-nullable enum, and an invalid non-empty
  name (which gives `(1 = 0)` or `(1 = 1)`).
- [ ] **Step 3: Golden.** In `GoldenCases.CSharpNulls()`, write `new() { NullSemantics = NullSemantics.CSharp }`. Run
  `green.sh`. Expected: only the four `enum.name.nullable.csharp.*` cases and `enum.name.nullable.text.csharp.ne` change,
  in every dialect. Review the received files, then approve. List the changed case names in the ledger.
- [ ] **Step 4: Run** `green.sh` (Expected: PASS) and `integration.sh` (Expected: PASS). Update the public-API snapshot
  (`NullSemantics` added, `UseRelationalNullSemantics` removed).
- [ ] **Step 5: Commit:** "Replace UseRelationalNullSemantics with NullSemantics; nullable enum names follow C# under CSharp
  semantics (System.Data review D3b)".

### Task 5: Oracle — the empty string is NULL

**Files:** `System.Data/DataSqlBuilder.Expressions.cs`, `System.Data/DataSqlBuilder.Methods.cs`; test
`System.Data.Tests/OracleEmptyStringTests.cs` (new); the Oracle golden file (listed cases only).

- [ ] **Step 1: Write the failing tests.** `OracleEmptyStringTests`, over `new OracleDataSqlBuilder()` and `GoldenOrder`
  (`N = "t0.\"Name\""`, `T = "t0.\"Note\""`). Each asserts the WHERE text and the number of parameters:
  - `OracleEmptyString_Equal`: `o.Name == ""` → `WHERE (N IS NULL)`, 0 parameters;
  - `OracleEmptyString_NotEqual`: `o.Note != ""` → `WHERE (T IS NOT NULL)`, 0;
  - `OracleEmptyString_Captured`: `string empty = ""; o.Name == empty` → `WHERE (N IS NULL)`, 0;
  - `OracleEmptyString_ConstantOnTheLeft`: `"" == o.Name` → `WHERE (N IS NULL)`, 0;
  - `OracleEmptyString_Equals`: `string.Equals(o.Name, "")` and `o.Name.Equals("")` → `WHERE (N IS NULL)`, 0;
  - `OracleEmptyString_Match` (theory: Contains, StartsWith, EndsWith, and Contains with `OrdinalIgnoreCase`) →
    `WHERE (N IS NOT NULL)`, 0;
  - `OracleEmptyString_IsNullOrEmpty`: → `WHERE (T IS NULL)`, 0;
  - `OracleEmptyString_IsNullOrWhiteSpace`: → `WHERE (T IS NULL OR TRIM(T) IS NULL)`, 0;
  - `OracleEmptyString_NonEmptyUnchanged`: `o.Name == "a"` → `WHERE (N = :p0)`, 1;
  - `OtherDialects_KeepTheEmptyStringParameter` (theory over Ms, Postgre, My, Lite): `o.Name == ""` → contains
    `= @p0)` with the parameter value `""`.

  Run `green.sh "FullyQualifiedName~OracleEmptyStringTests"`. Expected: FAIL (a parameter is emitted).
- [ ] **Step 2: Implement.** Add a private `IsEmptyStringConstant(Expression e)`: the expression is of type `string`,
  `!DataQueryArgs.TryGetSlot(e, …)`, and `TryEvaluateConstant(e, out object? v) && v is ""`. When
  `Definition.EmptyStringIsNull`:
  - in `WriteBinary`, after the NULL-constant test and before the slot test: for `==`/`!=` with an empty-string side,
    write `(<other> IS NULL)` or `(<other> IS NOT NULL)`;
  - in string `Equals` (instance and static, with or without comparison), the same;
  - in `WriteStringMatch`, when the value expression is an empty-string constant: `(<operand> IS NOT NULL)`;
  - in `IsNullOrEmpty`: `(<c> IS NULL)`;
  - in `IsNullOrWhiteSpace`: `(<c> IS NULL OR ` + trim + ` IS NULL)`.

  An empty string reaching through a compiled-query argument is a parameter: nothing changes (see the README note in
  Task 8).
- [ ] **Step 3: Golden.** Run `green.sh`. Expected: only the Oracle cases `string.contains.empty`,
  `string.contains.empty.ci`, `string.startswith.empty`, `string.endswith.empty`, `string.equals.empty`, `string.empty.eq`,
  `string.empty.ne`, `string.empty.captured`, `string.isnullorempty` and `string.isnullorwhitespace` change. Review
  `Oracle.received.sql` and approve it. List the cases in the ledger.
- [ ] **Step 4: Run** `green.sh`. Expected: PASS.
- [ ] **Step 5: Commit:** "Honour Oracle's empty-string-is-NULL rule in comparisons and string tests (System.Data review D3b)".

### Task 6: Compiled-query slot nullability from the generator

**Files:**
- Modify: `System.Data/DataQueryArgs.cs` (`Register` overload, `Registration`, `IsNullableSlot`),
  `System.Data/DataSqlBuilder.Expressions.cs` (`IsNullableArgumentSlot`), `System.Generators/DataQueryArgsGenerator.Model.cs`
  (`SlotModel.IsNullable`), `System.Generators/DataQueryArgsGenerator.Parser.cs`, `System.Generators/DataQueryArgsGenerator.Emitter.cs`
- Test: `System.Generators.Tests/DataQueryArgsGeneratorTests.cs`, `System.Data.Tests/CompiledSlotNullabilityTests.cs` (new)

**Interfaces — Produces:**

```csharp
// DataQueryArgs
public static void Register<TArgs>(Func<TArgs> placeholder, string[] slotNames, bool[] nullableSlots)
	where TArgs : IDataQueryArgs;
internal static bool IsNullableSlot(PropertyInfo property, int index);
// generator model
private sealed record SlotModel(string Name, bool IsInt, int ParameterIndex, bool Settable, bool IsNullable);
```

- [ ] **Step 1: Write the failing generator tests.** Add the overload to the stub `DataQueryArgs` in the test source
  (line 31): `public static void Register<TArgs>(System.Func<TArgs> placeholder, string[] slotNames, bool[] nullableSlots) where TArgs : IDataQueryArgs { }`.
  - `EmitsSlotNullability`: under `#nullable enable`, a `[DataQueryArgs] public sealed partial record Filter(string Name, string? Alias, int? Age, int Count, System.Collections.Generic.List<int>? Ids);`
    gives output containing `new string[] { "Name", "Alias", "Age", "Count", "Ids" }, new bool[] { false, true, true, false, true }`.
  - `ObliviousReferenceSlot_IsNullable`: under `#nullable disable`, `partial record Filter(string Name)` →
    `new bool[] { true }`.
  - Existing assertions such as `Assert.Contains("Register<global::App.Filter>", output)` keep passing.

  Run `green.sh "FullyQualifiedName~DataQueryArgsGeneratorTests"`. Expected: FAIL.
- [ ] **Step 2: Implement the generator.** In the Parser, compute

```csharp
// A Nullable<T> value is nullable; a reference type is nullable unless annotated non-null (oblivious counts as
// nullable); an unconstrained type parameter is neither a value nor a reference type, and counts as nullable.
bool isNullable = property.Type.IsValueType
	? property.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
	: !property.Type.IsReferenceType || property.NullableAnnotation != NullableAnnotation.NotAnnotated;
```

  Pass it to `SlotModel`. In the Emitter, replace the trailing slot-name list with
  `new string[] { "A", "B" }, new bool[] { true, false });`, writing `true`/`false` in lowercase. Run the generator
  tests. Expected: PASS.
- [ ] **Step 3: Write the failing data tests.** `CompiledSlotNullabilityTests`:

```csharp
[DataQueryArgs]
public sealed partial record NameFilter(string Name, string? Alias);

public sealed class HandFilter : IDataQueryArgs
{
	public string Name { get; init; } = "";

	public object?[] ReadSlots() => [Name];
}
```

  - `GeneratedArgs_NonNullableReferenceSlot_IsPlain`: over `LiteDataSqlBuilder`,
    `DataQuery.Compile<GoldenOrder, NameFilter, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Name == a.Name && o.Note == a.Alias).Select(o => o.Id)).Bind(new NameFilter("n", null)).BuildSelect(builder).Sql`
    contains `(t0."Name" = @p0)` and `((t0."Note" = @p1) OR (t0."Note" IS NULL AND @p1 IS NULL))`.
  - `SameSql_WithNullabilityInfoContextOnAndOff`: read the switch
    (`AppContext.TryGetSwitch("System.Reflection.NullabilityInfoContext.IsSupported", out bool original)`). With the
    switch set to `false`, then to `true`, build the SQL through a new `LiteDataSqlBuilder` and a new compiled query
    (the plan cache is per builder), and assert both are equal. Restore the original value (or `true`) in `finally`. The
    class sits in `[Collection(nameof(CompiledSlotNullabilityTests))]`, defined with
    `[CollectionDefinition(nameof(CompiledSlotNullabilityTests), DisableParallelization = true)]` as `SelectorCacheTests`
    does, because the switch is process-wide.
  - `HandRegisteredReferenceSlot_IsTreatedAsNullable`: `DataQueryArgs.Register(static () => new HandFilter(), "Name")`
    (two-argument form); the `o.Name == a.Name` SQL contains `(t0."Name" IS NULL AND @p0 IS NULL)`.
  - `Register_NullabilityLengthMismatch_Throws`: `Register(static () => new HandFilter(), ["Name"], [true, false])` →
    `ArgumentException`.

  Run `green.sh "FullyQualifiedName~CompiledSlotNullabilityTests"`. Expected: `SameSql_…` FAIL, and the Register
  overload is missing (compile error).
- [ ] **Step 4: Implement the data side.** `Registration(Func<IDataQueryArgs> Placeholder, string[] SlotNames, bool[]? NullableSlots)`.
  The new overload validates `nullableSlots.Length == slotNames.Length`
  (`ArgumentException($"'{typeof(TArgs).Name}' declares {slotNames.Length} slots but {nullableSlots.Length} nullability flags.", nameof(nullableSlots))`)
  and the arity. The existing overload stores `null`.

```csharp
/// <summary>
/// Returns whether a slot can be bound to <see langword="null"/>: a <see cref="Nullable{T}"/> value, a reference type the
/// generator saw annotated <c>?</c> or oblivious, or any reference slot of a generic holder or of a type registered
/// without nullability (unknown is nullable: a longer predicate, never a wrong row).
/// </summary>
internal static bool IsNullableSlot(PropertyInfo property, int index)
{
	Type type = property.PropertyType;
	if (type.IsValueType)
	{
		return Nullable.GetUnderlyingType(type) is not null;
	}

	return property.DeclaringType is not { } declaring
		|| IsGenericHolder(declaring)
		|| !_registrations.TryGetValue(declaring, out Registration? registration)
		|| registration.NullableSlots is not { } flags
		|| flags[index];
}
```

  In the builder, `IsNullableArgumentSlot` becomes
  `operand is MemberExpression { Member: PropertyInfo property } && DataQueryArgs.TryGetSlot(property, out int index) && DataQueryArgs.IsNullableSlot(property, index)`
  (after unwrapping `Convert`). The `AppContext` switch read and `NullabilityInfoContext` are deleted.
- [ ] **Step 5: Run** `green.sh`. Expected: PASS. The golden corpus is unchanged: its compiled cases use generic holders.
  Update the public-API snapshot (the new overload).
- [ ] **Step 6: Commit:** "Take compiled-query slot nullability from the generator (System.Data review D3b)".

### Task 7: Immutable `DataQueryBuilder<TData>`

**Files:** `System.Data/DataQuery.cs`; tests `System.Data.Tests/DataQueryImmutabilityTests.cs` (new),
`System.Data.Tests/DataQueryTests.cs` (`Build_Should_Snapshot_Builder_Collections`: `_ = builder.OrderBy(…)`), and any
existing test expecting the joined-predicate `NotSupportedException` at `Where` time (it moves to `Build()`/`Select`).

**Interfaces — Produces:** the public surface is unchanged, except that every method returning `DataQueryBuilder<TData>`
carries `[Pure]` and returns a new instance. Internal:

```csharp
internal DataQueryBuilder(DataQuerySource? source);   // DataQuery.For uses it
private DataQueryBuilder(State state);
private sealed record State(
	DataQuerySource? Source,
	ImmutableArray<PredicateTerm> Predicates,
	ImmutableArray<IJoinClause> Joins,
	ImmutableArray<LambdaExpression> GroupBy,
	ImmutableArray<LambdaExpression> Having,
	ImmutableArray<OrderClause> OrderBy,
	int? Skip,
	int? Take,
	int? Top,
	bool IsDistinct);
private readonly record struct PredicateTerm(LambdaExpression Lambda, ExpressionType CombineWith, bool Negate);
```

- [ ] **Step 1: Write the failing tests.** `DataQueryImmutabilityTests` (SQL through `new LiteDataSqlBuilder()`):
  - `Branches_DoNotShareState`: `var root = DataQuery.For<GoldenOrder>().Where(o => o.Active);`,
    `var a = root.OrderBy(o => o.Id).Take(5);`, `var b = root.Where(o => o.Quantity > 1);`. Then `root.Build()` has no
    ORDER BY, `Take == null`, and SQL `WHERE (t0."Active" = 1)`. `a.Build()` has that WHERE and one ORDER BY. `b.Build()`
    has an empty `OrderBy`, `Take == null`, and `WHERE ((t0."Active" = 1) AND (t0."Quantity" > @p0))`.
  - `EveryBuilderMethod_ReturnsANewInstance`: a theory over `Func<DataQueryBuilder<GoldenOrder>, DataQueryBuilder<GoldenOrder>>`
    for `Where`, `OrWhere`, `WhereNot`, the three joined `Where`s (over a builder already joined), `InnerJoin`,
    `LeftJoin`, `RightJoin`, `FullJoin`, `CrossJoin`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`,
    `Skip`, `Take`, `Top`, `Page`, `Distinct`, `GroupBy`, `Having`. For each: `Assert.NotSame(root, step(root))`, and
    the SQL of `root.Build()` equals the SQL computed before the call.
  - `Having_Twice_CombinesWithAnd`: `.GroupBy(o => o.Status).Having(o => SqlFunctions.Count() > 1).Having(o => SqlFunctions.Sum(o.Quantity) > 10).Select(o => o.Status)`
    → SQL contains `HAVING ((COUNT(*) > @p0) AND (SUM(t0."Quantity") > @p1))`.
  - `JoinedPredicate_NarrowFirst_Builds`: `.InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id).Where<GoldenLine>((o, l) => l.Amount > 5m).Where<GoldenCustomer, GoldenLine>((o, c, l) => c.City == "x").Select(o => o.Id)`
    does not throw, and its WHERE is `WHERE ((t2."Amount" > @p0) AND (t1."City" = @p1))`. The same two calls in the
    other order build too, with the two conditions swapped.
  - `IncompatiblePredicates_ThrowAtBuild`: `.InnerJoin<GoldenCustomer>(…).InnerJoin<GoldenLine>(…).Where<GoldenCustomer>((o, c) => c.City == "x").Where<GoldenLine>((o, l) => l.Amount > 1m)`
    does not throw, but `.Build()` throws `NotSupportedException`.
  - `OrWhere_AppliesToTheAccumulatedPredicate`: `.Where(o => o.Active).Where(o => o.Quantity > 1).OrWhere(o => o.Name == "x")`
    → `WHERE (((t0."Active" = 1) AND (t0."Quantity" > @p0)) OR (t0."Name" = @p1))` (today's text; this test passes
    before and after the change and guards the fold order).
  - `BuilderMethods_ArePure`: every public instance method of `DataQueryBuilder<GoldenOrder>` whose return type is
    `DataQueryBuilder<GoldenOrder>` has `System.Diagnostics.Contracts.PureAttribute`.

  Run `green.sh "FullyQualifiedName~DataQueryImmutabilityTests"`. Expected: `Branches_…`, `EveryBuilderMethod_…`,
  `Having_Twice_…`, `JoinedPredicate_…` and `BuilderMethods_ArePure` FAIL; `IncompatiblePredicates_…` FAILS (it throws
  at `Where`).
- [ ] **Step 2: Implement.** Every builder method becomes
  `[Pure] public DataQueryBuilder<TData> X(…) { validate as today; return new(_state with { … }); }` over
  `ImmutableArray.Add`. The `Top`/`Skip`/`Take`/`Page` mutual-exclusion checks read `_state`. `AddPredicate` appends
  `new PredicateTerm(predicate, combineWith, negate)`. `Having` appends to `Having`. The `Select` overloads call one
  private `Create<TResult>(LambdaExpression selector)`, which computes `Combine(_state.Predicates)` and
  `Combine(Having as AND terms)`:

```csharp
/// <summary>
/// Folds the predicate terms, in call order, into one lambda: AND/OR as each call asked, the whole accumulated predicate
/// on the left (<c>.Where(a).Where(b).OrWhere(c)</c> is <c>(a AND b) OR c</c>). The lambda takes the delegate type and
/// parameters of the term with the most parameters; every other term's parameters are mapped onto those by position among
/// the parameters of the same type. The delegate type is always one a caller wrote, never built at run time (Native AOT).
/// </summary>
private static LambdaExpression? Combine(ImmutableArray<PredicateTerm> terms)
{
	if (terms.IsEmpty)
	{
		return null;
	}

	LambdaExpression shape = terms[0].Lambda;
	foreach (PredicateTerm term in terms)
	{
		if (term.Lambda.Parameters.Count > shape.Parameters.Count)
		{
			shape = term.Lambda;
		}
	}

	ReadOnlyCollection<ParameterExpression> target = shape.Parameters;
	Expression? body = null;
	foreach (PredicateTerm term in terms)
	{
		Expression mapped = ReplaceParameters(term.Lambda.Body, MapOnto(term.Lambda, target));
		if (term.Negate)
		{
			mapped = Expression.Not(mapped);
		}

		body = body is null
			? mapped
			: term.CombineWith == ExpressionType.OrElse ? Expression.OrElse(body, mapped) : Expression.AndAlso(body, mapped);
	}

	return Expression.Lambda(shape.Type, body!, target);
}

private static Dictionary<ParameterExpression, ParameterExpression> MapOnto(LambdaExpression lambda, IReadOnlyList<ParameterExpression> target)
{
	var map = new Dictionary<ParameterExpression, ParameterExpression> { [lambda.Parameters[0]] = target[0] };
	var used = new HashSet<int>();
	for (int i = 1; i < lambda.Parameters.Count; i++)
	{
		ParameterExpression parameter = lambda.Parameters[i];
		int match = -1;
		for (int j = 1; j < target.Count; j++)
		{
			if (target[j].Type == parameter.Type && used.Add(j))
			{
				match = j;
				break;
			}
		}

		map[parameter] = match >= 0
			? target[match]
			: throw new NotSupportedException(
				"Predicates over different joined entities cannot be combined across calls: write them in one lambda, " +
				"for example Where<TJoin1, TJoin2>((x, a, b) => ...).");
	}

	return map;
}
```

  A single term is its own lambda, negated when asked. `Combine` handles that case: the loop above produces the same
  lambda body, and the parameters are the term's own. The old `CombinePredicates` and `SameParameterTypes` are deleted.
  `DataQuery.For` calls the new `internal DataQueryBuilder(DataQuerySource? source)`.
- [ ] **Step 3: Run** `green.sh`. Expected: PASS, with the golden corpus unchanged (a single chain builds the same
  lambdas). Fix `Build_Should_Snapshot_Builder_Collections` (`_ =`) and move any `Where`-time exception assertion to
  `Build()`, one line each; list them in the ledger. Update the public-API snapshot: expect
  `[System.Diagnostics.Contracts.Pure]` on each builder method and no other change.
- [ ] **Step 4: Commit:** "Make DataQueryBuilder immutable; combine HAVING with AND and joined predicates in any order
  (System.Data review D3b)".

### Task 8: Documentation and measurements

**Files:** `System.Data/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `ARCHITECTURE.md`.

- [ ] **Step 1: Measure.** Run `bench.sh after`. Record the numbers next to the Task 0 baseline in the ledger (mean and
  allocated, per benchmark).
- [ ] **Step 2: README** (`System.Data/README.md`):
  - A new `### Dialects` section after `### Sources`: the five built-ins; "derive from a built-in definition and
    override what differs", with the `PipeDialect` example from Task 3 adapted to `SqlServerDialect`
    (`MaxInClauseValues` plus one hook); `new DataSqlBuilder(definition, options)`; DI registration with
    `services.AddSingleton<IDataSqlBuilder>(new DataSqlBuilder(new MyDialect()))`.
  - Rewrite `### Null Semantics`: `NullSemantics.Relational` (default) against `NullSemantics.CSharp`, the
    nullable-enum-name table (the four rows of Task 4), and compiled-query slots (nullable when the generator saw `?` or
    oblivious; generic holders and hand-registered types treat reference slots as nullable).
  - In `### Predicate Composition`: the builder is immutable (`q = q.Where(…)`); a base query can be shared; `Having`
    combines with `AND`; joined predicates combine in any order.
  - Oracle note under `### Supported Predicate Shapes`: `''` is NULL. Comparisons with `""`, `Contains("")` and friends,
    `IsNullOrEmpty` and `IsNullOrWhiteSpace` follow C#. An empty string passed through a compiled-query argument is
    bound as a parameter, which Oracle compares as NULL.
- [ ] **Step 3: BREAKING-CHANGES.md** under `## 10.1.0`, one entry per row of spec Section 6 (Before/After, **Why**,
  **Migration**), plus:
  - `DataQuerySource.Render` is no longer part of the public surface (it could not be overridden: the constructor is
    private protected);
  - `DataSqlBuilderBase.IsDatabaseGeneratedIdentity` is gone (use `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]`);
  - joined predicates that cannot share a parameter list now throw at `Build()`/`Select`, not at `Where`;
  - `UseRelationalNullSemantics = true` ↔ `NullSemantics.CSharp` (the old name described the opposite of its effect).
- [ ] **Step 4: MIGRATION.md:** a "Custom SQL builders" walkthrough. A `DataSqlBuilderBase` subclass that overrode
  `QuoteIdentifier`, `AppendPaging`, `TranslateConcat` and `MaxInClauseValues` becomes a `SqlDialectDefinition` (or a
  built-in subclass) overriding `QuoteIdentifier`, `WritePaging`, `WriteConcat` and `MaxInClauseValues`, with a table
  mapping every old protected hook to its definition member (from rule R6). Add "Mutating builder calls" (`q.Where(…);`
  → `q = q.Where(…);`) and the `NullSemantics` rename.
- [ ] **Step 5: CHANGELOG.md:** `### Xpandables.Data — System.Data review (D3b)` with Added (`DataSqlBuilder`,
  `SqlDialectDefinition` and the five built-ins, `SqlWriter`, `SqlFragment`, the kinds, `SqlValueSet`,
  `SqlIdentityInsert`, `NullSemantics`, `DataQueryArgs.Register(…, bool[])`), Changed (named builders derive from
  `DataSqlBuilder`; linear SQL emission with the before/after numbers; parameter names follow the SQL text; immutable
  `DataQueryBuilder`; `Having` combines; Oracle `''`; nullable enum names under `CSharp`; slot nullability from the
  generator), Removed (`DataSqlBuilderBase`, `UseRelationalNullSemantics`).
- [ ] **Step 6: ARCHITECTURE.md:** the SQL generation section. `DataSqlBuilder` (the translator) → `SqlDialectDefinition`
  (data + hooks) → `SqlWriter` (one buffer, fragments). Replace `DataSqlBuilderBase` in the diagram at line 318.
- [ ] **Step 7: Check the README samples compile.** Reuse the D3a `readme-check` project if it is present in the D3a
  workspace; otherwise compile the new snippets in a scratch test. Then commit: "Document the SQL builder architecture
  (System.Data review D3b)".

### Task 9: Final verification and review

- [ ] `green.sh`: both libraries at 0 warnings, all tests pass. Record the counts.
- [ ] `integration.sh`: all pass.
- [ ] `flow.sh`: the nuspec dependency on the generators, the empty consumer clean, and the AOT consumer published with
  0 IL warnings and running correctly (the translator changed, so re-prove AOT).
- [ ] Build `System.Data.Benchmarks` with 0 warnings (`LIBS=System.Data.Benchmarks/System.Data.Benchmarks.csproj TESTS= green.sh`).
- [ ] `grep -rn "DataSqlBuilderBase\|UseRelationalNullSemantics\|NullabilityInfoContext" System.Data System.Data.Tests System.Data.IntegrationTests System.Data.Benchmarks System.Data/README.md ARCHITECTURE.md`
  → only BREAKING-CHANGES/MIGRATION/CHANGELOG history mentions (the `.md` files at the root are excluded by the path
  list).
- [ ] Check `docs/superpowers/pending-adjustments.md`: add rows only if another library references a removed API (expected
  none: `grep -rn "DataSqlBuilderBase\|UseRelationalNullSemantics" --include=*.cs .` outside System.Data*).
- [ ] Final whole-branch review on the most capable model (`superpowers:requesting-code-review`) of
  `git diff master...HEAD`. Its brief includes: the spec, this plan, the ruling, the Review Focus list, and "git
  stash/checkout/reset/clean are forbidden; read-only review". Fix the findings (RED first for behaviour), and record
  deferred minors in the ledger.
- [ ] Update the memory file `library-review-program.md` (D3b done, next D3c). Commit any fixes: "Fix the final-review
  findings of the System.Data review (D3b)".
