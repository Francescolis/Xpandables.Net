# System.Data D4 Finalisation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close Xpandables.Data — no reflection left, the D3d backlog and the SQLite schema row closed, the usual green bar.

**Architecture:** Two public extension points replace reflection (`DataSqlBuilderOptions.ConfigureTableValuedParameter`,
`SqlDialectDefinition.BindsParametersByPosition` with `SqlWriter` re-numbering copied fragments); `SqlDialectDefinition.QualifyTable`
lets SQLite drop the schema; the backlog items are local fixes in the transaction, interceptor, paging, value-object and
generator code, each driven by a failing test.

**Tech Stack:** .NET 10, C#, xUnit v3, Roslyn incremental generators, Testcontainers (PostgreSQL, MySQL, SQL Server), SQLite, Docker SDK container.

**Spec:** `docs/superpowers/specs/2026-09-30-system-data-d4-finalisation-design.md`

## Global Constraints

- Native AOT by source generation; no reflection fallback; no `UnconditionalSuppressMessage` in Xpandables.Data.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Never `[Obsolete]`.
- Oracle stays verified by SQL text only (no container).
- Tests run in the .NET SDK container (Smart App Control blocks local test DLLs): `green.sh`, `integration.sh`, `flow.sh`.
- Xpandables.Events is edited only where the SQLite change requires it (its test support and README).
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never push.
- Golden SQL: other dialects byte-identical unless the task says otherwise; the SQLite schema cases change on purpose.

## Review Focus

1. A statement that repeats a fragment holding a compiled-query slot on Oracle — each copy must be bound (pinned in Task 2 by `Oracle_RepeatedFragmentWithASlot_BindsEveryCopy`).
2. A table type registered in options but no binder, reached through `SqlFunctions.InTable` without options — must fail at build time with the option named (pinned in Task 1 by `InTable_WithoutABinder_ThrowsWhenBuilt`).
3. SQLite with a custom dialect keeping schemas, through `DataBuilder.UseSqlDialect` — the option must reach the builder (pinned in Task 4 by `SchemaAsAttachedDatabase_KeepsTheSchema`).
4. `GetPaginationAsync` racing a page whose reader fails before its first row — must not hang (pinned in Task 7 by `Pagination_WhenTheReaderFailsBeforeItsFirstRow_Counts`).
5. A consumer abandoning a paged or plain reader mid-stream — the span and `CommandExecutedAsync` still end, once (pinned in Task 6 by `Reader_AbandonedMidStream_EndsTheCommandOnce`).

---

### Task 0: Workspace

**Files:**
- Create: `.superpowers/sdd/2026-09-30-system-data-d4-finalisation/{progress.md,green.sh,integration.sh,flow.sh,flow-probe/}` (git-ignored)

- [ ] **Step 1: Create the workspace from the post-commit-hook scripts and the D3a probe**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-09-30-system-data-d4-finalisation; mkdir -p $W
sed "s#2026-09-30-data-post-commit-hook#2026-09-30-system-data-d4-finalisation#" .superpowers/sdd/2026-09-30-data-post-commit-hook/green.sh > $W/green.sh
sed "s#2026-09-30-data-post-commit-hook#2026-09-30-system-data-d4-finalisation#" .superpowers/sdd/2026-09-30-data-post-commit-hook/integration.sh > $W/integration.sh
cp -r .superpowers/sdd/2026-09-28-system-data-d3a-generated-mapping/flow-probe $W/flow-probe && rm -rf $W/flow-probe/bin $W/flow-probe/obj
sed -e "s#2026-09-28-system-data-d3a-generated-mapping#2026-09-30-system-data-d4-finalisation#" -e '/flow-empty/d' -e '/empty consumer/,/no Xpandables generated source/d' .superpowers/sdd/2026-09-28-system-data-d3a-generated-mapping/flow.sh > $W/flow.sh
printf '# SDD ledger — plan: docs/superpowers/plans/2026-09-30-system-data-d4-finalisation.md\n' > $W/progress.md
bash $W/green.sh 2>&1 | tail -4
```

Expected: Generators 164, Data 1039, Events 298 passing (baseline).

---

### Task 1: SQL Server table-valued parameters through an app-supplied binder

**Files:**
- Modify: `System.Data/DataSqlBuilderOptions.cs` (new option), `System.Data/IDataSqlBuilder.cs` (`SqlParameter.ConfigureTableValued`),
  `System.Data/SqlServerDialect.cs:113-148`, `System.Data/SqlParameterBinder.cs:149-240`
- Test: `System.Data.Tests/SqlBuilderInCollectionTests.cs`, `System.Data.Tests/Golden/GoldenCases.cs` (options of the TVP cases),
  `System.Data.IntegrationTests/DialectTests.cs` (SQL Server only test)

**Interfaces:**
- Produces: `public Action<DbParameter, string>? DataSqlBuilderOptions.ConfigureTableValuedParameter { get; set; }`;
  `public Action<DbParameter, string>? SqlParameter.ConfigureTableValued { get; init; }`.

- [ ] **Step 1: Failing unit tests** (in `SqlBuilderInCollectionTests.cs`)

```csharp
[Fact]
public void InTable_WithoutABinder_ThrowsWhenBuilt()
{
	var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions());
	int[] ids = [1, 2];

	NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
		builder.BuildSelect(DataQuery.For<InRow>().Where(r => SqlFunctions.InTable(r.Id, ids, "dbo.IntList")).Build()));

	Assert.Contains(nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter), error.Message, StringComparison.Ordinal);
}

[Fact]
public void TableValued_CallsTheBinder_WithTheTypeName()
{
	string? seen = null;
	var options = new DataSqlBuilderOptions { ConfigureTableValuedParameter = (_, typeName) => seen = typeName };
	int[] ids = [1, 2];
	SqlQueryResult result = new MsDataSqlBuilder(options)
		.BuildSelect(DataQuery.For<InRow>().Where(r => SqlFunctions.InTable(r.Id, ids, "dbo.IntList")).Build());

	using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
	using DbCommand command = connection.CreateCommand();
	result.ApplyParameters(command, SqlDialect.SqlServer);

	Assert.Equal("dbo.IntList", seen);
	Assert.IsType<System.Data.DataTable>(command.Parameters[0].Value);
}
```

Use the entity the file already uses for `InTable` (replace `InRow` with it). Existing tests there that register
`TableTypeNames` or call `InTable` get `ConfigureTableValuedParameter = static (_, _) => { }` in their options.

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~SqlBuilderInCollectionTests"` — Expected: compile error (option missing).

- [ ] **Step 3: Implement**

`DataSqlBuilderOptions.cs` (after `TableTypeNames`):

```csharp
/// <summary>
/// Gets or sets how a SQL Server table-valued parameter is configured on the provider's parameter: Xpandables.Data does
/// not reference the provider, so the application, which does, sets its table type name and structured type:
/// <c>(parameter, typeName) => { var p = (SqlParameter)parameter; p.TypeName = typeName; p.SqlDbType = SqlDbType.Structured; }</c>.
/// </summary>
/// <remarks>Without it, a set that resolves to a table type (<see cref="TableTypeNames"/>, <see cref="SqlFunctions.InTable{T}"/>)
/// throws <see cref="NotSupportedException"/> when the SQL is built; set <see cref="UseCollectionParameters"/> to
/// <see langword="false"/> for chunked <c>IN</c> lists instead.</remarks>
public Action<DbParameter, string>? ConfigureTableValuedParameter { get; set; }
```

`SqlParameter` (after `Values`):

```csharp
/// <summary>Gets the application's configuration of a table-valued parameter on the provider's parameter (the table
/// type name is <see cref="TypeName"/>).</summary>
public Action<DbParameter, string>? ConfigureTableValued { get; init; }
```

`SqlServerDialect.WriteCollectionMembership`, before writing the TVP:

```csharp
Action<DbParameter, string> configure = options.ConfigureTableValuedParameter
	?? throw new NotSupportedException(
		$"The set bound to the table type '{resolved}' needs DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter)}: " +
		"Xpandables.Data does not reference the provider, so the application sets the parameter's TypeName and " +
		"SqlDbType.Structured there. Set DataSqlBuilderOptions.UseCollectionParameters to false for chunked IN lists instead.");
```

and `ConfigureTableValued = configure,` in the `SqlParameter` initializer.

`SqlParameterBinder`: delete `StructuredAccessor`, `_structuredAccessorCache`, `_structuredBoxed`, `ResolveStructuredAccessor`,
`using System.Reflection;`; `ApplyTableValued` becomes:

```csharp
private static void ApplyTableValued(DbParameter dbParam, in SqlParameter param, IReadOnlyList<object?> values)
{
	string typeName = param.TypeName
		?? throw new InvalidOperationException(
			$"Table-valued parameter '{param.Name}' requires a TypeName naming a user-defined table type.");
	Action<DbParameter, string> configure = param.ConfigureTableValued
		?? throw new NotSupportedException(
			$"Table-valued parameter '{param.Name}' has no ConfigureTableValued: set " +
			"DataSqlBuilderOptions.ConfigureTableValuedParameter, or build it with SqlParameter.ConfigureTableValued.");

	dbParam.Value = BuildStructuredTable(values, ResolveElementType(values, param.ElementType, param.Name));
	configure(dbParam, typeName);
}
```

`BuildStructuredTable`: remove the `IL2067` suppression; the column type comes from:

```csharp
/// <summary>The admitted element types as literals, so the trimmer sees each one.</summary>
[return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors
	| DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields
	| DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties)]
private static Type ColumnType(Type elementType) =>
	elementType == typeof(int) ? typeof(int)
	: elementType == typeof(long) ? typeof(long)
	: elementType == typeof(short) ? typeof(short)
	: elementType == typeof(Guid) ? typeof(Guid)
	: elementType == typeof(string) ? typeof(string)
	: elementType == typeof(DateTime) ? typeof(DateTime)
	: elementType == typeof(decimal) ? typeof(decimal)
	: elementType == typeof(double) ? typeof(double)
	: elementType == typeof(bool) ? typeof(bool)
	: elementType == typeof(byte) ? typeof(byte)
	: elementType == typeof(sbyte) ? typeof(sbyte)
	: elementType == typeof(char) ? typeof(char)
	: elementType == typeof(float) ? typeof(float)
	: elementType == typeof(uint) ? typeof(uint)
	: elementType == typeof(ulong) ? typeof(ulong)
	: elementType == typeof(ushort) ? typeof(ushort)
	: elementType == typeof(DateTimeOffset) ? typeof(DateTimeOffset)
	: elementType == typeof(TimeSpan) ? typeof(TimeSpan)
	: elementType == typeof(byte[]) ? typeof(byte[])
	: throw new NotSupportedException($"Element type '{elementType}' cannot be a table-valued parameter column.");
```

Use the exact annotation `DataColumn(string, Type)` declares (read it from the build error if it differs) and
`new DataColumn("Value", ColumnType(elementType))`.

Golden cases that use table types (`GoldenCases.cs:236` `sql.intable`, `:282` options) get options with
`ConfigureTableValuedParameter = static (_, _) => { }`, so every approved file stays byte-identical.

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: all pass, golden unchanged, 0 warnings (no IL2067).

- [ ] **Step 5: SQL Server container test** (in `DialectTests.cs`, a `[Fact]` that returns early unless `Db.Dialect == SqlDialect.SqlServer`)

```csharp
[Fact]
public async Task TableValuedParameter_ThroughTheBinder()
{
	if (Db.Dialect != SqlDialect.SqlServer)
	{
		return;
	}

	DataRepository<Measure> measures = await MeasuresAsync();
	await Db.ExecuteAsync("IF TYPE_ID('dbo.D4IntList') IS NULL CREATE TYPE dbo.D4IntList AS TABLE (Value int NOT NULL)");
	var options = new DataSqlBuilderOptions
	{
		CollectionParameterThreshold = 2,
		ConfigureTableValuedParameter = static (parameter, typeName) =>
		{
			var sql = (Microsoft.Data.SqlClient.SqlParameter)parameter;
			sql.TypeName = typeName;
			sql.SqlDbType = SqlDbType.Structured;
		},
	};
	options.TableTypeNames[typeof(int)] = "dbo.D4IntList";
	int[] ids = [1, 2, 3];

	long count = await Db.Repository<Measure>(options).CountAsync(DataQuery.For<Measure>().Where(m => ids.Contains(m.Id)).Build());

	Assert.Equal(2, count);
}
```

Run: `P=System.Data.IntegrationTests bash $W/integration.sh "FullyQualifiedName~TableValuedParameter"` — Expected: PASS (3 dialect classes; two return early).

- [ ] **Step 6: Commit** — `git commit -m "SQL Server table-valued parameters through an app-supplied binder; no reflection (System.Data D4)"` with the trailer; ledger line `Task 1: complete (…)`.

---

### Task 2: Oracle never reuses a placeholder

**Files:**
- Modify: `System.Data/SqlDialectDefinition.cs` (flag), `System.Data/OracleDialect.cs`, `System.Data/SqlWriter.cs:47-55,109-142,300-343`,
  `System.Data/SqlParameterBinder.cs:47-51,355-385`
- Test: `System.Data.Tests/Golden/SqlGoldenTests.cs`, `System.Data.Tests/Golden/Oracle.approved.sql` (regenerated),
  `System.Data.Tests/CompiledDataQueryTests.cs`

**Interfaces:**
- Produces: `public virtual bool SqlDialectDefinition.BindsParametersByPosition => false;` (Oracle `true`).

- [ ] **Step 1: Failing tests**

`SqlGoldenTests.cs`:

```csharp
[Fact]
public void Oracle_EveryPlaceholder_AppearsOnce()
{
	foreach (GoldenCase golden in GoldenCases.All)
	{
		SqlQueryResult result;
		try
		{
			result = golden.Build(Create("Oracle", golden.Options));
		}
		catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
		{
			continue;
		}

		foreach (IGrouping<string, Match> placeholder in Regex.Matches(result.Sql, @":p\d+\b").GroupBy(match => match.Value))
		{
			Assert.True(placeholder.Count() == 1, $"{golden.Name}: {placeholder.Key} appears {placeholder.Count()} times");
		}
	}
}
```

`CompiledDataQueryTests.cs`:

```csharp
[Fact]
public void Oracle_RepeatedFragmentWithASlot_BindsEveryCopy()
{
	CompiledDataQuery<CompiledProduct, decimal?, CompiledProduct> compiled = DataQuery.Compile<CompiledProduct, decimal?, CompiledProduct>(args =>
		DataQuery.For<CompiledProduct>().Where(p => p.Price != args.Value).Build());
	var builder = new OracleDataSqlBuilder(new DataSqlBuilderOptions { NullSemantics = NullSemantics.CSharp });

	SqlQueryResult bound = compiled.Bind(5m).BuildSelect(builder);

	string[] placeholders = [.. Regex.Matches(bound.Sql, @":p\d+\b").Select(match => match.Value)];
	Assert.True(placeholders.Length >= 2, bound.Sql);
	Assert.Equal(placeholders.Length, placeholders.Distinct().Count());
	Assert.All(bound.Parameters, parameter => Assert.Equal(5m, parameter.Value));
}
```

(`CompiledProduct.Price` must be nullable for the null-safe expansion; if it is not, use an entity of that file with a
nullable decimal or int column and adjust the value.)

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~Oracle_"` — Expected: FAIL (placeholders repeated).

- [ ] **Step 3: Implement**

`SqlDialectDefinition`: `/// <summary>Gets whether the provider binds parameters by position: a placeholder is then never written twice.</summary> public virtual bool BindsParametersByPosition => false;` — `OracleDialect`: `public override bool BindsParametersByPosition => true;`.

`SqlWriter`:

```csharp
private readonly bool _bindsByPosition;
// constructor: _bindsByPosition = definition.BindsParametersByPosition;

private readonly record struct Entry(string? Text, Action<SqlWriter>? Render, int Start, int Length, int FirstParameter = 0, int ParameterCount = 0);
```

In `Write(SqlFragment)`: the `>= 0` case becomes

```csharp
case >= 0:
	if (_bindsByPosition && entry.ParameterCount > 0)
	{
		CopyRenumbered(entry);
	}
	else
	{
		CopyWithin(entry.Start, entry.Length);
	}

	return this;
```

and the first write records its parameters:

```csharp
int start = _text.Length;
int firstParameter = Parameters.Count;
_fragments[fragment.Index] = entry with { Start = Writing };
// … render as today …
_fragments[fragment.Index] = entry with { Start = start, Length = _text.Length - start, FirstParameter = firstParameter, ParameterCount = Parameters.Count - firstParameter };
```

New members:

```csharp
/// <summary>
/// Writes a fragment again for a provider binding by position: the copy declares its own parameters (same values, same
/// compiled-query slots) under new names, so no placeholder is written twice.
/// </summary>
private void CopyRenumbered(Entry entry)
{
	var renames = new Dictionary<string, string>(entry.ParameterCount, StringComparer.Ordinal);
	for (int i = 0; i < entry.ParameterCount; i++)
	{
		SqlParameter original = Parameters[entry.FirstParameter + i];
		string name = string.Create(CultureInfo.InvariantCulture, $"p{Parameters.Count}");
		Parameters.Add(original with { Name = name });
		renames[ParameterPrefix + original.Name] = ParameterPrefix + name;
	}

	string text = _text.ToString(entry.Start, entry.Length);
	Write(Placeholder().Replace(text, match => renames.TryGetValue(match.Value, out string? renamed) ? renamed : match.Value));
}

[GeneratedRegex(@"[:@]p\d+\b", RegexOptions.CultureInvariant)]
private static partial Regex Placeholder();
```

(`SqlWriter` becomes `public sealed partial class`.) `SqlParameterBinder`: delete `BindByName`, `_bindByName`, the
`dialect == SqlDialect.Oracle` call and the `IL2075` suppression.

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: the new tests pass; `Sql_MatchesTheApprovedCorpus(Oracle)` fails with a
  `Oracle.received.sql`. Review the diff: only renamed placeholders and added parameter lines in cases that repeat a
  fragment. Copy it over `Oracle.approved.sql`; the other four dialects unchanged. Re-run: all pass. Ledger the case
  names that changed.

- [ ] **Step 5: Commit** — "Oracle never reuses a placeholder; BindByName reflection removed (System.Data D4)".

---

### Task 3: No-reflection guard

**Files:**
- Create: `System.Data.Tests/NoReflectionTests.cs`

- [ ] **Step 1: Test**

```csharp
namespace System.Data.Tests;

/// <summary>Xpandables.Data is AOT by generation: no member lookup by name, no suppressed trimming warning, no [Obsolete].</summary>
public sealed class NoReflectionTests
{
	[Theory]
	[InlineData("GetProperty(")]
	[InlineData("GetMethod(")]
	[InlineData("MethodInvoker")]
	[InlineData("UnconditionalSuppressMessage")]
	[InlineData("[Obsolete")]
	public void LibrarySources_DoNotContain(string token)
	{
		string library = Path.Combine(SqlGoldenTests.TestsSourceDirectory(), "..", "System.Data");
		string[] offenders = [.. Directory.EnumerateFiles(library, "*.cs", SearchOption.AllDirectories)
			.Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
				&& !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
			.Where(path => File.ReadLines(path).Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Contains(token, StringComparison.Ordinal)))
			.Select(Path.GetFileName)!];

		Assert.True(offenders.Length == 0, $"{token} in {string.Join(", ", offenders)}");
	}
}
```

(`TestsSourceDirectory()` must be `internal`; widen it if it is private.)

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~NoReflectionTests"` — Expected: PASS (Tasks 1–2 removed them). Mutation check: insert `_ = typeof(string).GetProperty("Length");` into any library method, run, see FAIL, revert.

- [ ] **Step 3: Commit** — "Guard: no reflection lookup, suppression or [Obsolete] in Xpandables.Data".

---

### Task 4: SQLite ignores the table schema by default

**Files:**
- Modify: `System.Data/SqlDialectDefinition.cs` (`QualifyTable`), `System.Data/SqliteDialect.cs`, `System.Data/DataSqlBuilder.Bindings.cs:101-107`
- Modify: `System.Events.Tests/Support/SqliteEventsDatabase.cs`, `System.Events/README.md:175-178`
- Test: `System.Data.Tests/SqliteSchemaTests.cs` (new), `System.Data.Tests/Golden/Lite.approved.sql` (5 `"sales"."Customers"` occurrences)

**Interfaces:**
- Produces: `public virtual string SqlDialectDefinition.QualifyTable(string? schema, string table)`; `public bool SqliteDialect.SchemaAsAttachedDatabase { get; init; }`.

- [ ] **Step 1: Failing tests**

```csharp
namespace System.Data.Tests;

public sealed class SqliteSchemaTests
{
	[Fact]
	public void Sqlite_WritesTheBareTable()
	{
		SqlQueryResult result = new LiteDataSqlBuilder().BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id));

		Assert.Contains("FROM \"Customers\"", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("\"sales\"", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SchemaAsAttachedDatabase_KeepsTheSchema()
	{
		SqlQueryResult result = new DataSqlBuilder(new SqliteDialect { SchemaAsAttachedDatabase = true })
			.BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id));

		Assert.Contains("FROM \"sales\".\"Customers\"", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SchemaAsAttachedDatabase_ReachesTheBuilder_ThroughDataBuilder()
	{
		var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
		services.AddXData(data => data.UseSqlite("Data Source=:memory:").UseSqlDialect(new SqliteDialect { SchemaAsAttachedDatabase = true }));
		using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
		IDataSqlBuilder builder = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IDataSqlBuilder>(provider);

		Assert.Contains("\"sales\".\"Customers\"", builder.BuildSelect(DataQuery.For<GoldenCustomer>().Select(c => c.Id)).Sql, StringComparison.Ordinal);
	}
}
```

(Match `UseSqlite`/`UseSqlDialect` to the actual `DataBuilder` API names; `GoldenCustomer` is `[Table("Customers", Schema = "sales")]`.)

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~SqliteSchemaTests"` — Expected: compile error.

- [ ] **Step 3: Implement**

`SqlDialectDefinition`:

```csharp
/// <summary>Writes a table's name, qualified by its schema when it has one.</summary>
/// <param name="schema">The schema (<c>[Table(Schema = …)]</c>), or <see langword="null"/>.</param>
/// <param name="table">The table.</param>
/// <returns>The quoted, qualified name.</returns>
public virtual string QualifyTable(string? schema, string table) =>
	string.IsNullOrEmpty(schema) ? QuoteIdentifier(table) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
```

`SqliteDialect`:

```csharp
/// <summary>
/// Gets whether a table's schema is written as the name of an attached database (<c>"sales"."Customers"</c>). By
/// default SQLite, which has no schemas, gets the bare table (<c>"Customers"</c>).
/// </summary>
public bool SchemaAsAttachedDatabase { get; init; }

/// <inheritdoc />
public override string QualifyTable(string? schema, string table) =>
	SchemaAsAttachedDatabase ? base.QualifyTable(schema, table) : QuoteIdentifier(table);
```

`DataSqlBuilder.Bindings.cs` `GetTableNameForType`: `return Definition.QualifyTable(metadata.Schema, metadata.Table);`
(check no other place joins schema and table: `grep -n "metadata.Schema\|\.Schema)" System.Data/*.cs`).

Events: `SqliteEventsDatabase` — delete `AttachingDataSource`, `AttachingConnection`, `EventDatabase`; `OpenEventDatabase()` opens
`_main`; the constructor runs the create script on it; `CreateProvider` uses
`data.UseDataSource(SqliteFactory.Instance.CreateDataSource($"Data Source={_main};Pooling=False"), SqlDialect.SQLite)`; the
remark says the SQLite dialect writes bare table names; `Dispose` deletes `_main` only. Callers of `EventDatabase` switch
to `OpenEventDatabase()` (grep). README lines 175-178 replaced by: "On SQLite the dialect writes bare table names (SQLite
has no schemas), so the tables live in the main database; `new SqliteDialect { SchemaAsAttachedDatabase = true }`
restores `"Event"."EventDomain"` for an attached database."

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: new tests pass; `Sql_MatchesTheApprovedCorpus(Lite)` fails; the received
  diff shows only `"sales"."Customers"` → `"Customers"` (5 lines); copy over `Lite.approved.sql`; re-run all green incl.
  Events 298. Then `P=System.Events.IntegrationTests bash $W/integration.sh` — Expected: 18 pass.

- [ ] **Step 5: Commit** — "SQLite writes bare table names; SchemaAsAttachedDatabase opts back in (System.Data D4)"; close the pending row in the docs task.

---

### Task 5: Transactions M1, M4, M5, M6, M9

**Files:**
- Modify: `System.Data/DataConnectionScope.cs:146-250`, `System.Data/DataTransactionParticipant.cs`, `System.Data/DataTransaction.cs:73-100`,
  `System.Data/SqlDialectDefinition.cs` + the five dialects (`MaxSavepointNameLength`)
- Test: `System.Data.Tests/DataTransactionFinalisationTests.cs` (new), `System.Data.IntegrationTests/TransactionScopeTests.cs`

**Interfaces:**
- Produces: `public virtual int SqlDialectDefinition.MaxSavepointNameLength => int.MaxValue;` (SQL Server 32, PostgreSQL 63, MySQL 64, Oracle 128);
  `internal static SqlDialectDefinition SqlDialectDefinition.Of(SqlDialect dialect)`.

- [ ] **Step 1: Failing tests** (SQLite unit tests; the ambient ones in the SQL Server integration class)

```csharp
using System.Data.Common;
using System.Data.Tests.Support;

namespace System.Data.Tests;

public sealed class DataTransactionFinalisationTests
{
	private static Task<SqliteDb> CreateAsync() => SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	[Fact] // M5
	public async Task Participant_AfterItsOuterCompleted_RollbackThrows_DisposeDoesNothing()
	{
		await using SqliteDb db = await CreateAsync();
		IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		IDataTransaction inner = await db.Scope.BeginTransactionAsync();
		await outer.CommitAsync();

		Assert.Throws<InvalidOperationException>(inner.Rollback);
		inner.Dispose();
		Assert.False(inner.IsRolledBack);
	}

}
```

M6 cannot mark a transaction rollback-only without a scope (System.Data exposes no internals to its tests), so its test
drives `DataConnectionScope` over a `DbConnection` stub:

```csharp
[Fact] // M6
public void RollbackOnlyCommit_WhoseRollbackFails_KeepsTheMessage_WithTheFailureInside()
{
	using var scope = new DataConnectionScope(new StubConnection(failRollback: true), SqlDialect.SqlServer);
	IDataTransaction outer = scope.BeginTransaction();
	scope.BeginTransaction().Rollback();                      // the participant refuses: rollback-only

	InvalidOperationException error = Assert.Throws<InvalidOperationException>(outer.Commit);

	Assert.Contains("inner transaction", error.Message, StringComparison.Ordinal);
	Assert.Equal("rollback failed", error.InnerException?.Message);
}

[Theory] // M9
[InlineData(SqlDialect.SqlServer, 32)]
[InlineData(SqlDialect.PostgreSql, 63)]
[InlineData(SqlDialect.MySql, 64)]
[InlineData(SqlDialect.Oracle, 128)]
public void SavepointName_LongerThanTheDialectAllows_Throws(SqlDialect dialect, int limit)
{
	using var scope = new DataConnectionScope(new StubConnection(failRollback: false), dialect);
	_ = scope.BeginTransaction();

	Assert.Throws<ArgumentException>(() => scope.BeginSavepoint(new string('a', limit + 1)));
	using IDataTransaction ok = scope.BeginSavepoint(new string('a', limit));
}
```

`StubConnection : DbConnection` (state Open after `Open()`, `BeginDbTransaction` returns a `StubTransaction : DbTransaction`
whose `Rollback()` throws `InvalidOperationException("rollback failed")` when asked, `Commit()`/`Save(string)`/`Release(string)`
do nothing; `CreateDbCommand` throws `NotSupportedException`). Put both stubs at the end of the file.

Integration (`TransactionScopeTests`, SQL Server):

```csharp
[Fact] // M1, M4
public async Task Ambient_HasAnActiveTransaction_AndRefusesASavepoint()
{
	using var ambient = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
	await using var connection = new SqlConnection(db.FullConnectionString);
	await using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
	await using IDataTransaction transaction = await scope.BeginTransactionAsync();

	Assert.True(scope.HasActiveTransaction);
	NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => scope.BeginSavepointAsync());
	Assert.Contains("local transaction", error.Message, StringComparison.Ordinal);
}
```

- [ ] **Step 2: Run** unit + integration filters — Expected: FAIL for each (M5 dispose marks rollback-only / rollback succeeds; M6 message replaced; M9 no check; M4 false; M1 returns a handle).

- [ ] **Step 3: Implement**

- M1 — `BeginSavepoint(Async)`, first line after `ThrowIfDisposed()`:
  `if (Transactions.Transaction.Current is not null) { throw new NotSupportedException("A savepoint needs a local transaction: the connection is enlisted in an ambient System.Transactions transaction."); }`
- M4 — `public bool HasActiveTransaction => _currentTransaction is { IsCompleted: false } || (_enlistedIn is { } ambient && ambient.Equals(Transactions.Transaction.Current) && ambient.TransactionInformation.Status == Transactions.TransactionStatus.Active);`
- M5 — participant: `Rollback()` → `ThrowIfCompleted(); if (outer.IsCompleted) throw new InvalidOperationException($"The outer transaction has already been {(outer.IsCommitted ? "committed" : "rolled back")}: the inner transaction cannot roll back."); _isRolledBack = true; outer.MarkRollbackOnly();` and `Dispose()` → `if (!IsCompleted && !outer.IsCompleted) { … }`.
- M6 — `DataTransaction.CommitAsync`/`Commit`, rollback-only branch:
  ```csharp
  try
  {
  	await RollbackAsync(CancellationToken.None).ConfigureAwait(false);
  }
  catch (Exception exception)
  {
  	throw new InvalidOperationException(RolledBackByInner().Message, exception);
  }

  throw RolledBackByInner();
  ```
  (same shape in `Commit`; add `#pragma warning disable CA1031` only if the analyzer requires it — it should not, the catch rethrows.)
- M9 — `SqlDialectDefinition`: `public virtual int MaxSavepointNameLength => int.MaxValue;`, overrides 32/63/64/128;
  `internal static SqlDialectDefinition Of(SqlDialect dialect) => dialect switch { SqlDialect.SqlServer => SqlServer, SqlDialect.PostgreSql => PostgreSql, SqlDialect.MySql => MySql, SqlDialect.Oracle => Oracle, _ => Sqlite };`;
  `SavepointName(string? name)`: after the character check,
  `int limit = SqlDialectDefinition.Of(_dialect).MaxSavepointNameLength; if (name.Length > limit) throw new ArgumentException($"A savepoint name has at most {limit} characters on {_dialect}.", nameof(name));`
  (`_dialect` = the constructor's `dialect` parameter; name it as the file does.)

- [ ] **Step 4: Run** `bash $W/green.sh` and `P=System.Data.IntegrationTests bash $W/integration.sh` — Expected: all pass.

- [ ] **Step 5: Commit** — "Transactions: ambient savepoint refused, ambient counts as active, participant after its outer, rollback failure kept inside, savepoint name limits (System.Data D4)".

---

### Task 6: Interceptors and telemetry M3, M7, M8

**Files:**
- Modify: `System.Data/DependencyInjection/IDataExtensions.Interceptors.cs:88-140`, `System.Data/DataTelemetry.cs:85-125`, `System.Data/DataRepository.cs:153-175,815-850,895-945`
- Test: `System.Data.Tests/DataTelemetryFinalisationTests.cs` (new)

- [ ] **Step 1: Failing tests**

```csharp
using System.Data.Tests.Support;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

public sealed class DataTelemetryFinalisationTests
{
	[Fact] // M3
	public void FlatInterceptor_AfterAddXData_KeepsTheTelemetryOptions()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite("Data Source=:memory:").WithTelemetry(options => options.RecordCommandText = true));
		services.AddXDataCommandInterceptor<RecordingInterceptor>();
		using ServiceProvider provider = services.BuildServiceProvider();

		var chain = Assert.IsType<DataCommandInterceptorChain>(provider.GetRequiredService<IDataCommandInterceptor>());
		Assert.True(chain.Telemetry?.RecordCommandText);
	}

	[Fact] // M7
	public async Task Reader_EndsItsCommand_WhenTheReaderCloses()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes VALUES (1, 'a'), (2, 'b')");
		var interceptor = new RecordingInterceptor();
		await using IAsyncEnumerator<Note> rows = db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build()).GetAsyncEnumerator();

		Assert.True(await rows.MoveNextAsync());
		Assert.Equal(0, interceptor.Executed);              // still reading
		while (await rows.MoveNextAsync())
		{
		}

		Assert.Equal(1, interceptor.Executed);
	}

	[Fact] // Review Focus 5
	public async Task Reader_AbandonedMidStream_EndsTheCommandOnce()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes VALUES (1, 'a'), (2, 'b')");
		var interceptor = new RecordingInterceptor();

		await foreach (Note _ in db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build()))
		{
			break;
		}

		Assert.Equal(1, interceptor.Executed);
		Assert.Equal(0, interceptor.Failed);
	}

	[Fact] // M7 failure while reading
	public async Task Reader_FailingWhileReading_ReportsTheFailure()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes VALUES (1, 'a')");
		var interceptor = new RecordingInterceptor();
		using var cancel = new CancellationTokenSource();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Note _ in db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build(), cancel.Token))
			{
				await cancel.CancelAsync();
			}
		});

		Assert.Equal(1, interceptor.Failed);
		Assert.Equal(0, interceptor.Executed);
	}

	[Fact] // M8
	public async Task ThrowingActivityListener_DoesNotSkipTheDurationHistogram()
	{
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Data",
			Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
			ActivityStopped = _ => throw new InvalidOperationException("listener failed"),
		};
		ActivitySource.AddActivityListener(listener);
		int recorded = 0;
		using var meter = new MeterListener
		{
			InstrumentPublished = (instrument, l) => { if (instrument.Meter.Name == "Xpandables.Data") { l.EnableMeasurementEvents(instrument); } },
		};
		meter.SetMeasurementEventCallback<double>((_, _, _, _) => Interlocked.Increment(ref recorded));
		meter.Start();
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

		_ = await db.Repository<Note>().CountAsync(DataQuery.For<Note>().Build());

		Assert.True(recorded >= 1);
	}

	private sealed class RecordingInterceptor : DataCommandInterceptor
	{
		public int Executed;
		public int Failed;

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref Executed);
			return ValueTask.CompletedTask;
		}

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref Failed);
			return ValueTask.CompletedTask;
		}
	}
}
```

(Match `WithTelemetry`/`Telemetry` to the actual builder and chain API; `Note` is the System.Data.Tests entity.)

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~DataTelemetryFinalisationTests"` — Expected: M3, M7 (executed before reading), M7 failure (no Failed), M8 (0 recorded) FAIL; abandoned may pass — keep it as a pin.

- [ ] **Step 3: Implement**

- M3 — `ChainFactory` exposes `public DataTelemetryOptions? Telemetry => telemetry;`; `AddInterceptorChain`, before creating the chain:
  `telemetry ??= (existing is not null && ChainFactory.Creates(existing) ? ((existing.IsKeyedService ? existing.KeyedImplementationFactory!.Target : existing.ImplementationFactory!.Target) as ChainFactory)?.Telemetry : null);`
  (compute `existing` first, then `chain`).
- M8 — `DataTelemetry.EndCommand`: record the histogram first in its own `try`, then set status and dispose the activity in a second `try`, each tracing its own failure.
- M7 — `DataRepository`: split the observation from `ExecuteInterceptedAsync`:

```csharp
/// <summary>One command's observation: its span, its start and its interceptor callbacks, ended exactly once.</summary>
private sealed class CommandObservation(DataRepository<TData> owner, DataCommandContext context, Activity? activity, long start)
{
	private int _ended;

	public async ValueTask SucceedAsync(int? rowsAffected, CancellationToken cancellationToken)
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0)
		{
			TimeSpan duration = Stopwatch.GetElapsedTime(start);
			DataTelemetry.EndCommand(activity, context, owner.ConnectionScope.Dialect, duration, failure: null);
			await owner.NotifyAsync(() => owner._interceptor.CommandExecutedAsync(context, duration, rowsAffected, cancellationToken), context).ConfigureAwait(false);
		}
	}

	public async ValueTask FailAsync(Exception exception)
	{
		if (Interlocked.Exchange(ref _ended, 1) == 0)
		{
			TimeSpan duration = Stopwatch.GetElapsedTime(start);
			DataTelemetry.EndCommand(activity, context, owner.ConnectionScope.Dialect, duration, exception);
			await owner.NotifyAsync(() => owner._interceptor.CommandFailedAsync(context, duration, exception, CancellationToken.None), context).ConfigureAwait(false);
		}
	}
}

private async ValueTask<CommandObservation> StartObservingAsync(DataCommandContext context, CancellationToken cancellationToken)
{
	await ConnectionScope.EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
	await NotifyAsync(() => _interceptor.CommandExecutingAsync(context, cancellationToken), context).ConfigureAwait(false);
	bool recordCommandText = _interceptor is DataCommandInterceptorChain { Telemetry.RecordCommandText: true };
	return new CommandObservation(this, context, DataTelemetry.StartCommand(context, ConnectionScope.Dialect, recordCommandText), Stopwatch.GetTimestamp());
}
```

`ExecuteInterceptedAsync` (scalar/non-query) = `StartObservingAsync` → `try { result = await execute(...) } catch (Exception e) { await observation.FailAsync(e); throw; }` → `await observation.SucceedAsync(rowsAffected(result), ct)`.
New `ExecuteReaderObservedAsync(command, context, behavior, ct)` returns `(DbDataReader Reader, CommandObservation Observation)` with the same catch around `ExecuteReaderAsync`. `ReadRowsAsync` becomes:

```csharp
await using (command.ConfigureAwait(false))
{
	(DbDataReader reader, CommandObservation observation) = await ExecuteReaderObservedAsync(command, context, behavior, cancellationToken).ConfigureAwait(false);
	try
	{
		await using (reader.ConfigureAwait(false))
		{
			while (await ReadObservedAsync(reader, observation, cancellationToken).ConfigureAwait(false))
			{
				yield return MapObserved(reader, map, observation);
			}
		}
	}
	finally
	{
		await observation.SucceedAsync(rowsAffected: null, CancellationToken.None).ConfigureAwait(false);   // no-op after a failure
	}
}
```

with

```csharp
private static async ValueTask<bool> ReadObservedAsync(DbDataReader reader, CommandObservation observation, CancellationToken cancellationToken)
{
	try
	{
		return await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
	}
	catch (Exception exception)
	{
		await observation.FailAsync(exception).ConfigureAwait(false);
		throw;
	}
}

private static T MapObserved<T>(DbDataReader reader, Func<DbDataReader, T> map, CommandObservation observation)
{
	try
	{
		return map(reader);
	}
	catch (Exception exception)
	{
		observation.FailAsync(exception).AsTask().GetAwaiter().GetResult();
		throw;
	}
}
```

(`MapObserved` blocks only on the interceptor callback of a failure; if the analyzer objects, make it async and await it in the loop body before `yield return`.) The read-back reader (`DataRepository.cs:~828`) uses `ExecuteReaderObservedAsync` and ends its observation after its `await using (reader)` block, failing it on any exception in between.

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: all pass (existing interceptor tests adjust only if they asserted `CommandExecutedAsync` before reading; ledger any such change as a ruling).

- [ ] **Step 5: Commit** — "Interceptors and telemetry: flat interceptor keeps telemetry options, readers end at close, histogram before the span (System.Data D4)".

---

### Task 7: Paged total waits for the first row

**Files:**
- Modify: `System.Data/DataRepository.cs:215-330`
- Test: `System.Data.Tests/PagedTotalTests.cs` (new)

- [ ] **Step 1: Failing tests**

```csharp
using System.Data.Tests.Support;

namespace System.Data.Tests;

public sealed class PagedTotalTests
{
	[Fact]
	public async Task Pagination_RequestedBeforeTheFirstRow_WaitsForIt()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes VALUES (1, 'a'), (2, 'b'), (3, 'c')");
		var gate = new TaskCompletionSource();
		var interceptor = new PausingInterceptor(gate.Task);      // pauses CommandExecutingAsync of the page reader
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().Skip(0).Take(2).Build());

		Task<List<Note>> reading = page.ToListAsync().AsTask();
		await interceptor.Paused;                                  // the reader is about to open
		Task<Pagination> pagination = page.GetPaginationAsync().AsTask();
		gate.SetResult();

		Assert.Equal(2, (await reading).Count);
		Assert.Equal(3, (await pagination).TotalCount);
	}

	[Fact] // Review Focus 4
	public async Task Pagination_WhenTheReaderFailsBeforeItsFirstRow_Counts()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes VALUES (1, 'a')");
		var interceptor = new FailingFirstReaderInterceptor();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().Skip(0).Take(1).Build());

		await Assert.ThrowsAnyAsync<Exception>(async () => await page.ToListAsync());
		Pagination pagination = await page.GetPaginationAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(1, pagination.TotalCount);
	}
}
```

Write `PausingInterceptor` (its `CommandExecutingAsync` for `DataCommandOperationType.Reader` sets `Paused` then awaits the gate)
and `FailingFirstReaderInterceptor` (throws from `CommandExecutingAsync` the first time for a reader — if `NotifyAsync` swallows
interceptor failures, make it fail by closing the connection instead; adjust and ledger). Match `Skip/Take`/`Pagination.TotalCount` names.

- [ ] **Step 2: Run** — Expected: the first test FAILS (`TotalCount` null); the second passes or fails — keep it as a pin.

- [ ] **Step 3: Implement** — in `QueryPagedAsync`: a `TaskCompletionSource<bool> totalSettled` (created with
  `TaskCreationOptions.RunContinuationsAsynchronously`) replaced under the gate each time `readerOpen` becomes true; the map
  sets it right after the `Interlocked.Exchange` of the total; the reader's `finally` sets it (`TrySetResult`) before
  `readerOpen = false`. The pagination factory:

```csharp
async ct =>
{
	Task<bool>? settled = null;
	await commandGate.WaitAsync(ct).ConfigureAwait(false);
	try
	{
		if (!readerOpen)
		{
			await EnsureTotalAsync(ct).ConfigureAwait(false);
		}
		else if (totalInRow && Interlocked.Read(ref total) < 0)
		{
			settled = totalSettled.Task;
		}
	}
	finally
	{
		_ = commandGate.Release();
	}

	if (settled is not null)
	{
		// Outside the gate: the page's own loop needs no gate to read its first row.
		_ = await settled.WaitAsync(ct).ConfigureAwait(false);
		if (Interlocked.Read(ref total) < 0)
		{
			await commandGate.WaitAsync(ct).ConfigureAwait(false);
			try
			{
				await EnsureTotalAsync(ct).ConfigureAwait(false);   // an empty or failed page: count
			}
			finally
			{
				_ = commandGate.Release();
			}
		}
	}

	long known = Interlocked.Read(ref total);
	return Pagination.FromSkipTake(query.Skip, query.Take, known < 0 ? null : known);
}
```

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: all pass.

- [ ] **Step 5: Commit** — "Paged total: a pagination request during the page waits for its first row (System.Data D4)".

---

### Task 8: Value objects and generation

**Files:**
- Modify: `System.Data/DataValues.cs:100-118`, `System.Data/DataSqlBuilder.Expressions.cs:129-135`, `System.Data/DataSqlBuilder.Methods.cs:543-560`,
  `System.Generators/DataRecordGenerator.Parser.cs:130-140,287-293,357-395`, `System.Generators/DataRecordGenerator.Model.cs:92-99`,
  `System.Generators/DataRecordGenerator.Emitter.cs:60-83`
- Test: `System.Data.Tests/DataValueFinalisationTests.cs` (new), `System.Generators.Tests/DataRecordGeneratorTests.cs`

- [ ] **Step 1: Failing tests**

System.Data.Tests (use the existing `[DataValue]` test types, e.g. the `Rank` data value of `GoldenOrder`/`ValueOrder`; read `GoldenModel.cs:88-110`):

```csharp
[Fact] // mixed operator
public void OrderingOperator_WithTheValueOnTheRight_IsRejected()
{
	NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
		new MsDataSqlBuilder().BuildSelect(DataQuery.For<ValueOrder>().Where(o => 3 < o.Rank).Select(o => o.Id)));
	Assert.Contains("data value", error.Message, StringComparison.Ordinal);
}

[Fact] // Oracle '' in a set of data values
public void Oracle_SetOfDataValues_HoldingAnEmptyString_TestsIsNull()
{
	ValueName[] names = [new(""), new("x")];
	string sql = new OracleDataSqlBuilder().BuildSelect(DataQuery.For<ValueOrder>().Where(o => names.Contains(o.Label)).Select(o => o.Id)).Sql;
	Assert.Contains("IS NULL", sql, StringComparison.Ordinal);
}

[Fact] // table type by primitive
public void SetOfDataValues_ResolvesTheTableTypeByItsPrimitive()
{
	var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 1, ConfigureTableValuedParameter = static (_, _) => { } };
	options.TableTypeNames[typeof(int)] = "dbo.IntList";
	OrderKey[] keys = [new(1), new(2)];
	string sql = new MsDataSqlBuilder(options).BuildSelect(DataQuery.For<ValueOrder>().Where(o => keys.Contains(o.Key)).Select(o => o.Id)).Sql;
	Assert.Contains("SELECT * FROM @p", sql, StringComparison.Ordinal);
}
```

(Replace `Rank`, `Label`/`ValueName`, `Key`/`OrderKey` with the data-value members the test model actually has; add a
`[DataValue]` string wrapper and int wrapper to the test model if missing.)

Probe race — deterministic test through the public API is not possible; pin the order instead: `DataValues.TryGet` marks the
probe after `RunModuleConstructor` returns — covered by review, ledgered as a ruling (no test can force the interleaving).

Generator tests (`DataRecordGeneratorTests.cs`):

```csharp
[Fact]
public void ValueDeclaredByAReferencedAssembly_IsRegisteredByTheConsumer()
{
	CSharpCompilation library = CSharpCompilation.Create(
		"Lib",
		[CSharpSyntaxTree.ParseText(Usings + """
			[assembly: DataValue(typeof(Lib.Plain))]

			namespace Lib;

			[DataValue]
			public readonly record struct LibId(long Value);

			public readonly record struct Plain(short Value);
			""")],
		References(),
		new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
	CSharpCompilation app = Compile(Usings + """
		namespace App;

		[DataRecord]
		public sealed class Item
		{
			public Lib.LibId Id { get; set; }

			public Lib.Plain Rank { get; set; }
		}
		""").AddReferences(Image(library));
	GeneratorDriver driver = CSharpGeneratorDriver.Create(new DataRecordGenerator()).RunGeneratorsAndUpdateCompilation(app, out Compilation output, out _);

	Assert.Empty(output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
	string registrations = driver.GetRunResult().Results[0].GeneratedSources.Single(s => s.HintName == "DataRecords.Registrations.g.cs").SourceText.ToString();
	Assert.Contains("global::System.Data.DataValues.Register<global::Lib.Plain, short>(static value => value.Value, static primitive => new global::Lib.Plain(primitive), \"Value\");", registrations);
	Assert.DoesNotContain("Register<global::Lib.LibId", registrations);
}

[Fact]
public void TwoPropertiesOneColumn_Xdr006_IsReportedAtTheSecondProperty()
{
	GeneratorRun run = Run(Usings + """
		namespace App;

		[DataRecord]
		public sealed class Twice
		{
			public int Id { get; set; }

			[Column("code")]
			public string A { get; set; } = "";

			[Column("Code")]
			public string B { get; set; } = "";
		}
		""");
	Diagnostic error = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XDR006");
	Assert.Equal("B", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
}
```

(Match the exact wrap expression to what `DataValueShape` produces for `Plain` — read the existing `Register` output of
`DataValueGeneratorTests`.)

- [ ] **Step 2: Run** `bash $W/green.sh "FullyQualifiedName~DataValueFinalisationTests|FullyQualifiedName~DataRecordGeneratorTests"` — Expected: FAIL.

- [ ] **Step 3: Implement**

- Probe: `if (!_probed.ContainsKey(type)) { RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle); _probed.TryAdd(type, true); return _converters.TryGetValue(type, out converter); }` (running a module constructor twice is a no-op for the runtime).
- Operators: `string? valueProperty = DataValues.ValuePropertyOf(binary.Left.Type) ?? DataValues.ValuePropertyOf(binary.Right.Type);` and name the type that matched in the message.
- Oracle `''`: in `WriteSetMembership`, test `Primitive(value) is string { Length: 0 }` where `static object? Primitive(object? value) => value is not null && DataValues.TryUnwrap(value, out object? primitive) ? primitive : value;` (both the `Any` and the `Where`).
- Element type: `Type elementType = …; if (DataValues.TryGetPrimitiveType(elementType, out Type? primitive)) { elementType = primitive; }` before creating the `SqlValueSet`.
- Generator: `ValueColumnModel` gains `bool RegisterHere`; `ValueColumn(...)` sets it to `!DataValueShape.IsDeclaredOn(candidate) && !ownValues().Contains(name)` where `ownValues` is `DataValueShape.DeclaredBy(compilation.Assembly)` (add that helper next to `DeclaredByAssemblies`, sharing its loop). `EmitRegistrations` writes, before the records' `Register` lines, one line per distinct `ValueTypeName` among `RegisterHere` columns:
  `global::System.Data.DataValues.Register<{ValueTypeName}, {PrimitiveTypeName}>(static value => value.{ValueProperty}, static primitive => {string.Format(WrapFormat, "primitive")}, "{ValueProperty}");`
  (for a nullable struct column use the underlying value type name).
- XDR006: report at the second property's location — carry the property's `Location` in the column parse (`column.Location`) and pass it instead of `location`.

- [ ] **Step 4: Run** `bash $W/green.sh` — Expected: all pass, golden unchanged.

- [ ] **Step 5: Commit** — "Value objects: operators on either side, Oracle '' in sets, sets by primitive, cross-assembly registration, XDR006 location, probe order (System.Data D4)".

---

### Task 9: Container coverage

**Files:**
- Modify: `System.Data.IntegrationTests/DialectTests.cs`

- [ ] **Step 1: Tests** (run on PostgreSQL, MySQL, SQL Server)

```csharp
[Fact]
public async Task PagedTotal_FromTheFirstRow()
{
	DataRepository<Measure> measures = await MeasuresAsync();
	IAsyncPagedEnumerable<Measure> page = measures.QueryPagedAsync(DataQuery.For<Measure>().OrderBy(m => m.Id).Skip(0).Take(1).Build());

	List<Measure> rows = await page.ToListAsync();

	Assert.Single(rows);
	Assert.Equal(2, (await page.GetPaginationAsync()).TotalCount);
}

[Fact]
public async Task Exists_AndJoin()
{
	DataRepository<Measure> measures = await MeasuresAsync();

	Assert.True(await measures.ExistsAsync(DataQuery.For<Measure>().Where(m => m.Name == "abc").Build()));
	Assert.False(await measures.ExistsAsync(DataQuery.For<Measure>().Where(m => m.Name == "none").Build()));
	List<int> joined = await measures.QueryAsync(DataQuery.For<Measure>()
		.InnerJoin<Measure>((m, other) => m.Id == other.Id, "other")
		.Where<Measure>((m, other) => other.Value > 100m)
		.Select(m => m.Id)).ToListAsync();
	Assert.Equal([2], joined);
}

[Fact]
public async Task CompiledNullSlot_MatchesNull()
{
	DataRepository<Measure> measures = await MeasuresAsync();
	CompiledDataQuery<Measure, string?, Measure> byNick = DataQuery.Compile<Measure, string?, Measure>(args =>
		DataQuery.For<Measure>().Where(m => m.Nick == args.Value).Build());

	Assert.Equal([1], (await measures.QueryAsync(byNick.Bind(null)).ToListAsync()).Select(m => m.Id));
	Assert.Equal([2], (await measures.QueryAsync(byNick.Bind("x")).ToListAsync()).Select(m => m.Id));
}
```

(Match `ExistsAsync`, `OrderBy`, `Skip/Take` and join API names to the repository; `Nick` is null for row 1, "x" for row 2.)

- [ ] **Step 2: Run** `P=System.Data.IntegrationTests bash $W/integration.sh` — Expected: pass (coverage; a failure is a real dialect bug → fix it test-first and ledger it).

- [ ] **Step 3: Commit** — "Container coverage: paged total, EXISTS, joins, compiled null slot (System.Data D4)".

---

### Task 10: AOT publish check

**Files:**
- Modify: `$W/flow-probe/Program.cs` (git-ignored)

- [ ] **Step 1: Extend the probe** — make `Doc` `[Table("Docs", Schema = "app")]` (the SQLite bare-table path); register
  `data.ConfigureSqlBuilder(options => options.ConfigureTableValuedParameter = static (_, _) => { })` (match the builder API)
  so the binder path is rooted; add a compiled query with a `string` slot:
  `CompiledDataQuery<Doc, string, Doc> byTitle = DataQuery.Compile<Doc, string, Doc>(args => DataQuery.For<Doc>().Where(d => d.Title == args.Value).Build());`
  and check `(await docs.QueryAsync(byTitle.Bind("theirs")).ToListAsync()).Count == 1` in the exit condition.

- [ ] **Step 2: Run** `bash $W/flow.sh` — Expected: `publish rc=0`, no `IL2xxx/IL3xxx` line, `run rc=0`.

- [ ] **Step 3: Ledger** `Task 10: complete (flow.sh → publish 0 warnings, run 0)` (nothing to commit in the repo).

---

### Task 11: Docs and closing

**Files:**
- Modify: `System.Data/IDataRepository.cs` (XML docs of `InsertAsync(TData)`, `InsertAsync<TIdentity>`, `UpdateAsync(TData)`),
  `System.Data/DataConnectionFactory.cs` (`ConnectionString` remark, M12), `docs/superpowers/specs/2026-09-28-system-data-d2-infrastructure-design.md` (M13),
  `System.Data/README.md` (TVP binder, SQLite schema, savepoint limits/ambient), `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`,
  `docs/superpowers/backlog/2026-09-29-system-data-d3d.md`, `docs/superpowers/pending-adjustments.md` (SQLite row removed)

- [ ] **Step 1: Write the docs**
  - `IDataRepository`: "The entity's generated columns (identity, computed, `[Timestamp]`) are read back into it in the same round trip."
  - M12: "May differ from the configured string: a provider can normalise it (Npgsql drops the password once opened)."
  - M13: replace the `SupportsSavepoints` sentence with "Savepoints are not gated on `DbTransaction.SupportsSavepoints` (SqlClient and MySqlConnector report false); a provider without them throws from `Save`."
  - BREAKING-CHANGES section "### No reflection; SQLite bare tables; transaction rules (Xpandables.Data)": `ConfigureTableValuedParameter` required for TVPs; Oracle placeholders never reused (more parameters); SQLite bare table names (`SchemaAsAttachedDatabase`); `QualifyTable`, `BindsParametersByPosition`, `MaxSavepointNameLength`; savepoint in ambient throws; participant rollback after outer throws; rollback-only commit inner exception; readers end their command at close; flat interceptor keeps telemetry.
  - MIGRATION: the one-line binder for SqlClient; `new SqliteDialect { SchemaAsAttachedDatabase = true }` for attached databases.
  - CHANGELOG `### Xpandables.Data — D4` with one line per change.
  - Backlog file: a closing paragraph "D4 (2026-09-30): done" listing that only Oracle runtime verification remains.
  - Pending row (`System.Data | …SqliteDialect.cs`) removed.

- [ ] **Step 2: Run** `bash $W/green.sh`, both integration suites — Expected: all green.

- [ ] **Step 3: Commit** — "Document System.Data D4; close the D3d backlog and the SQLite row".

---

### Task 12: Final review

- [ ] Dispatch one read-only Opus reviewer over `git diff 82d9c893..HEAD` (master when the branch started) with the spec, this plan's Review Focus and the ledger's rulings; forbid git state changes. Fix Critical/Important test-first in one pass; report minors; ledger; update memory; finishing menu.
