# System.Data (Xpandables.Data) review, part D3b — SQL builder architecture — design

Date: 2026-09-28 · Branch: `review/system-data-d3b` · Target version: **10.1.0** (Xpandables.Data, still unreleased)

## Goal

Fourth System.Data sub-review: D1 correctness (merged), D2 infrastructure (merged), D3a generated mapping (merged at
`bb48086b`), **D3b SQL builder architecture (this spec)**, then D3c (repository and mapping follow-ups).

D3b replaces the inheritance-based SQL builder with one fixed translator driven by a data-plus-hooks dialect
definition, removes the quadratic text copying in SQL generation, makes the query builder immutable, and closes the
null-semantics and dialect gaps D1 deferred.

After D3b:

- one translator, `DataSqlBuilder`, holds every translation rule; a dialect is a `SqlDialectDefinition`;
- custom dialects are supported, by deriving a public definition;
- a statement is written once into one buffer: build time is linear in the size of the expression;
- `DataQueryBuilder<TData>` is immutable: a shared base query can be branched safely;
- null semantics are an enum, and nullable enum names follow them;
- compiled-query slot nullability comes from the generator, not from `NullabilityInfoContext`;
- Oracle's `''`-is-NULL rule is honoured.

## Ground rules

- Public NuGet package: no public API removed for lack of in-repo usage; breaking changes allowed (owner: "do not
  take of breaking changes") and documented in `BREAKING-CHANGES.md` `## 10.1.0`, `MIGRATION.md` and `CHANGELOG.md`.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md` (none expected:
  the other users of `DataQuery.For` — AotProbe, SECURITY.md samples — use fluent chains, which immutability keeps
  working). System.Generators is edited for the slot-nullability emission.
- AOT by generation, no reflection fallback, no feature switch (owner rulings, 2026-09-28).
- "Green" = System.Data builds in Release with 0 warnings and System.Data.Tests passes; System.Generators(.Tests)
  stay green; the public-API snapshot (`System.Data.Tests/PublicApi/Xpandables.Data.approved.txt`) is updated and
  matches; System.Data.IntegrationTests passes (PostgreSQL, MySQL, SQL Server); System.Data.Benchmarks builds with 0
  warnings.
- Builds and tests run in the official .NET SDK container (`mcr.microsoft.com/dotnet/sdk:10.0`).
- Every behavior change is pinned by a test run RED first.
- Execution: inline (executing-plans), one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-28)

| # | Question | Decision |
|---|---|---|
| B1 | Scope | Two reviews: D3b = builder architecture and query API (this spec); D3c = repository and mapping follow-ups. |
| B2 | Custom dialects | Public dialect definition: users can write or adjust a dialect. |
| B3 | Architecture | A fixed core translator plus a definition holding the dialect's data and a small set of hooks. |
| B4 | Named builders | Kept as thin subclasses so existing construction and DI code compiles unchanged. |

## Section 1 — Types

**`DataSqlBuilder`** (new, public, `System.Data`) implements `IDataSqlBuilder` and holds the whole translator.

```csharp
public class DataSqlBuilder : IDataSqlBuilder
{
    public DataSqlBuilder(SqlDialectDefinition definition, DataSqlBuilderOptions? options = null);
    public SqlDialectDefinition Definition { get; }
    public DataSqlBuilderOptions Options { get; }
    // IDataSqlBuilder members, none virtual
}
```

- It is not `sealed` (the named builders derive from it) but has **no virtual, abstract or protected members**:
  deriving from it cannot change what it produces. Dialect behaviour varies only through the definition.
- `Dialect`, `ParameterPrefix`, `QuoteIdentifier`, `MaxParametersPerCommand`, `MaxRowsPerInsert` and
  `BuildInsertWithIdentity` delegate to the definition.

**The five named builders stay**, each a sealed one-liner with today's two constructors:

```csharp
public sealed class MsDataSqlBuilder : DataSqlBuilder
{
    public MsDataSqlBuilder() : this(null) { }
    public MsDataSqlBuilder(DataSqlBuilderOptions? options) : base(SqlDialectDefinition.SqlServer, options) { }
}
```

`PostgreDataSqlBuilder`, `MyDataSqlBuilder`, `OracleDataSqlBuilder` and `LiteDataSqlBuilder` follow the same pattern.
`DataSqlBuilderFactory`, `SqlDialect`, `IDataSqlBuilderFactory` and the DI extensions
(`IDataExtensions.SqlServices.cs`: `AddSingleton<IDataSqlBuilder, MsDataSqlBuilder>()`,
`AddXDataSqlServiceAccessor<TBuilder>()`) keep working unchanged.

**Removed:** `DataSqlBuilderBase` and its 70 protected members (`TranslateConcat`, `AppendPaging`,
`TranslateBinaryExpression`, `BuildSelectColumns`, `CreateSqlParameter`, …). A custom builder becomes a definition
(Section 2); the ones that overrode translator internals (expression visiting, bindings, SET clauses) have no
replacement by design.

**`SqlDialectDefinition`** (new, public, abstract) with five public, **non-sealed** built-ins: `SqlServerDialect`,
`PostgreSqlDialect`, `MySqlDialect`, `OracleDialect`, `SqliteDialect`. Shared instances:
`SqlDialectDefinition.SqlServer`, `.PostgreSql`, `.MySql`, `.Oracle`, `.Sqlite`. A user adjusts a dialect by deriving
from its built-in and overriding what differs, and passes it to `new DataSqlBuilder(definition, options)`.
Definitions are stateless and shared across threads; the built-ins are immutable singletons.

## Section 2 — The dialect definition

**Data (virtual get-only properties):**

| Member | Meaning | Today |
|---|---|---|
| `SqlDialect Dialect` | Which dialect this is (abstract) | `Dialect` |
| `string ParameterPrefix` | `@` or `:` | `ParameterPrefix` |
| `int MaxParametersPerCommand`, `int MaxRowsPerInsert`, `int MaxInClauseValues` | Provider limits | same names |
| `string TrueLiteral`, `string FalseLiteral` | Boolean literals | `TrueBooleanLiteral`, `FalseBooleanLiteral` |
| `string ExistsFromClause` | `FROM DUAL` on Oracle | same |
| `string LimitKeyword`, `bool LimitBeforeColumns` | `TOP` before the columns (SQL Server) or `LIMIT` after | same names |
| `bool SupportsRightAndFullJoins` | `false` on SQLite: `RIGHT`/`FULL` joins throw `NotSupportedException` | `AppendJoins` override |
| `bool EmptyStringIsNull` | `true` on Oracle only | — (new) |

**Hooks (virtual methods writing into a `SqlWriter`)** — each built-in overrides only what differs from the
definition's defaults, which reproduce today's `DataSqlBuilderBase` defaults:

- identifier quoting: `QuoteIdentifier(string)` (returns text; identifiers are short and cached per table);
- paging: `WritePaging(SqlWriter, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)` (today `AppendPaging`);
- inserts: `WriteInsertWithIdentity(…)` (today `BuildInsertWithIdentity<TData, TIdentity>` overrides) and
  `WriteInsertBatch(…)` (today Oracle's `RenderInsertBatch`, `INSERT ALL`);
- string operators: `WriteConcat`, `WriteLength`, `WriteSubstring`, `WriteIndexOf`, `WriteTrim(SqlTrimKind kind,
  operand, characters?)`, `WriteLike(SqlLikeKind kind, operand, pattern)` — one hook for
  `Contains`/`StartsWith`/`EndsWith`: the core builds and escapes the pattern parameter, the dialect writes `LIKE`,
  `ILIKE` or `LOWER(…) LIKE`;
- dates: `WriteDatePart`, `WriteDateTruncate`, `WriteDateAdd`;
- arithmetic: `WriteMathFunction`, `WriteModulo`, `WriteBitwise(SqlBitwiseKind, left, right)`;
- collections: `WriteCollectionMembership` (today `TranslateInCollection`: PostgreSQL `= ANY(@p)`, SQL Server
  table-valued parameter); it receives the value count and the builder options (`UseCollectionParameters`,
  `CollectionParameterThreshold`, `InClauseBatchSize`) and falls back to the core's chunked `IN` list;
- literals: `EscapeStringLiteral(string)`.

The exact hook list is fixed in the plan from today's overrides (Lite 26, Ms 13, My 24, Oracle 29, Postgre 26). Every
hook that exists today as a `Translate…`/`Append…` override maps to exactly one definition hook or data property; the
translator internals that no dialect overrides (`TranslateBinaryExpression`, `BuildSelectColumns`, bindings, …) become
private.

**Operands are `SqlFragment`s.** A hook never receives an operand's SQL text: it receives a `SqlFragment` and writes it
with `writer.Write(fragment)`. The first write renders the fragment into the writer; a second write of the same
fragment copies the already-rendered span from the buffer, so a hook that needs an operand twice
(`COALESCE(a, '') || …`, NULL-safe comparisons) costs no re-translation.

```csharp
public sealed class SqlWriter   // public: definitions write into it
{
    public SqlWriter Write(string text);
    public SqlWriter Write(char value);
    public SqlWriter Write(int value);
    public SqlWriter Write(SqlFragment fragment);
}

public readonly struct SqlFragment { }   // opaque; created only by the translator
```

`SqlTrimKind`, `SqlLikeKind` and `SqlBitwiseKind` are new public enums. `SqlDatePart` and `SqlDateInterval` already
exist.

## Section 3 — Emission

- Each statement is written into one `SqlWriter` over a `StringBuilder` taken from a small pool; the translator's
  methods write into it instead of returning strings. Text is appended once: build cost is linear in the size of the
  expression, which removes today's O(n²) copying (each `Translate…` returned a string its caller interpolated into a
  larger one).
- `SqlQueryResult` and the public `IDataSqlBuilder` surface are unchanged: the writer's text becomes the result's SQL.
- The writer counts the characters it appends (internal, read by the tests through reflection like
  `SelectorCompiler.CompiledCount`).

## Section 4 — Null semantics

**The enum.**

```csharp
public enum NullSemantics { Relational = 0, CSharp = 1 }
// DataSqlBuilderOptions
public NullSemantics NullSemantics { get; set; }   // default Relational: today's default SQL
```

It replaces `bool UseRelationalNullSemantics` (removed; `true` ↔ `CSharp`: the old option expanded comparisons to C#
semantics when `true`, the opposite of what its name said — owner ruling, 2026-09-29).

**Nullable enum names follow it.** For a nullable enum property `Status` compared through `ToString()`
(`e.Status.ToString() == name`), with `CSharp` semantics the SQL matches what C# returns, since a null
`Nullable<T>.ToString()` is `""`:

| C# | SQL (`CSharp`) |
|---|---|
| `== ""` | `Status IS NULL` |
| `!= ""` | `Status IS NOT NULL` |
| `== "Active"` | `Status = @p` |
| `!= "Active"` | `(Status <> @p OR Status IS NULL)` |

`Relational` keeps today's plain comparisons. A non-nullable enum keeps the D1 rule (a name `ToString()` never returns
makes the comparison false for every row).

**Compiled-query slot nullability from the generator.** `DataQueryArgsGenerator` emits the nullability of each slot
into the registration through a new overload (additive):

```csharp
public static void Register<TArgs>(Func<TArgs> placeholder, string[] slotNames, bool[] nullableSlots)
    where TArgs : IDataQueryArgs;
```

Nullable value types and reference types annotated `?` (or oblivious) are nullable. The builder reads this instead of
`NullabilityInfoContext`; the `AppContext` switch check goes. A type registered by hand through the existing
`Register(placeholder, slotNames)` overload, and the generic `DataQueryArgs<T1…>` holders, keep today's rule for
reference slots: treated as nullable (a longer predicate, never a wrong row). The SQL for a generated argument type is
then identical whether or not the application is trimmed.

**Oracle `''` as NULL.** When the definition's `EmptyStringIsNull` is `true`:

- a comparison with an empty-string constant or captured value becomes `IS NULL` (`==`) or `IS NOT NULL` (`!=`);
- `Contains("")`, `StartsWith("")` and `EndsWith("")` become `col IS NOT NULL` (C#: true for any non-null string);
- `string.IsNullOrEmpty(col)` becomes `col IS NULL`.

An empty string arriving through a compiled-query argument slot is unknown at translation time and is bound as a
parameter, which Oracle compares as NULL; the README documents this limit.

## Section 5 — Immutable query builder

- `DataQueryBuilder<TData>` holds an immutable state; every method returns a new builder and leaves the receiver
  unchanged (copy-on-write over arrays; chains are short, so the copies are small). A base query reused across
  branches no longer leaks joins, ordering, paging or predicates from one branch into another.
- Methods returning a builder get `[Pure]` (`System.Diagnostics.Contracts`).
- `Having` / `Having<TJoin>` combine with any existing HAVING predicate using `AND`, like `Where`, instead of replacing
  it.
- **Predicate merge is order-independent.** Predicates are kept as a list of (lambda, `AND`/`OR`, negated) and combined
  when the query is built. The combined predicate uses the delegate type of the lambda with the most parameters, and
  every other lambda's parameters are mapped onto it by position among the joined types. `.Where<B>(…).Where<A, B>(…)`
  now works as `.Where<A, B>(…).Where<B>(…)` already does. Two lambdas whose joined types cannot be placed on one
  parameter list still throw `NotSupportedException` (D1 ruling: no AOT-safe way to build a new `Func<…>` type).
- The D1 minor where a subclass's `BuildSelect(query)` override was bypassed by `First`/`Single`/`Exists`/paged calls is
  closed: `DataSqlBuilder` has no overridable members. A custom `IDataSqlBuilder` implementation remains responsible for
  all its members.

## Section 6 — Breaking changes (documented)

| Change | Replacement |
|---|---|
| `DataSqlBuilderBase` removed | Derive a `SqlDialectDefinition` (or a built-in one) and use `new DataSqlBuilder(definition, options)` |
| `DataSqlBuilderOptions.UseRelationalNullSemantics` removed | `true` → `NullSemantics = NullSemantics.CSharp` |
| `DataQueryBuilder<TData>` no longer mutates | Use the returned builder: `q = q.Where(…)` instead of `q.Where(…);` |
| `Having` combines instead of replacing | Build the single HAVING you want, or accept the `AND` |
| Oracle: `== ""`, `Contains("")` … results change | They now match C# (`''` is NULL on Oracle) |
| Nullable enum names under `CSharp` semantics | `!= "Active"` now keeps NULL rows; `== ""` matches NULL |
| Builder types derive from `DataSqlBuilder` | Only code that cast to `DataSqlBuilderBase` or overrode its members is affected |

## Section 7 — Tests

- **Existing SQL-text tests unchanged:** the 31 test files constructing the named builders (`new MsDataSqlBuilder(`
  ×124, `new PostgreDataSqlBuilder(` ×26, `new LiteDataSqlBuilder(` ×22, `new OracleDataSqlBuilder(` ×17,
  `new MyDataSqlBuilder(` ×14) keep asserting today's output for all five dialects. Output changes only where a test
  pins a deliberate change of Sections 4–5. Test decorators implementing `IDataSqlBuilder` keep compiling. Tests that
  subclass `DataSqlBuilderBase` are rewritten as definitions.
- **Custom dialect:** derive `SqliteDialect`, override one hook (e.g. `WriteConcat`) and one datum
  (`MaxInClauseValues`); assert the SQL and the batching.
- **Linear emission (deterministic):** for a 10,000-term `OR` chain and a 10,000-deep nested concatenation, the
  writer's appended-character count stays within 2× the final statement length (today it grows with the square of the
  depth).
- **Immutability:** branching two queries from one base leaves the base and the sibling unchanged; `Having` twice
  yields both predicates; `.Where<B>(…).Where<A, B>(…)` builds.
- **Null semantics:** the enum; the four nullable-enum-name cases under both semantics, text-asserted for all five
  dialects and executed on SQLite plus the three container databases (integration tests).
- **Oracle `''`:** SQL-text assertions (no Oracle container).
- **Slot nullability:** generator output (`System.Generators.Tests`) and the same SQL for a `[DataQueryArgs]` type with
  `System.Reflection.NullabilityInfoContext.IsSupported` on and off.
- **Performance:** `QueryBenchmarks` run before and after for `BuildSelect`; the numbers go in the ledger and the
  CHANGELOG entry.

## Out of scope (D3c)

- refreshing a `[Timestamp]` / `rowversion` after `UpdateAsync(entity)`;
- generated value-object unwrapping in `SqlParameterBinder` (no reflection over user value types);
- unknown-total caching when pagination is requested between reader open and first row (D1 minor);
- the D3a deferred minors (per-row `TryGet` for non-record server projections, shape rebuilt per execution, ungated
  Service/Handler generators in Data consumers, `DataRecordPlan` duplicate-column parity, version incremented before a
  later rollback, generator edge cases, client cache key omitting `TData`);
- the other D1 minors (throwing `RollbackAsync` in batch insert, interceptor `OperationCanceledException` traced as
  error, container coverage gaps).

## Documentation

- System.Data/README.md: dialect section (built-ins, custom definition example), null semantics, immutable builder,
  Oracle `''` note.
- BREAKING-CHANGES.md, MIGRATION.md (`DataSqlBuilderBase` → definition walkthrough; mutating builder calls), CHANGELOG.md
  (`### Xpandables.Data — System.Data review (D3b)`), ARCHITECTURE.md (SQL generation section).
