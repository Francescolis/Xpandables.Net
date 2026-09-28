# System.Data (Xpandables.Data) review, part D1 — correctness, tests and hygiene — design

Date: 2026-09-28 · Branch: `review/system-data` · Target version: **10.1.0** (Xpandables.Data)

## Goal

Fourth library of the library-by-library modernization program (after System.Net, System.AsyncPaged and
System.Handlers). The System.Data review is split in three successive sub-reviews, each with its own spec, plan and
merge (owner decision, 2026-09-28):

- **D1 (this spec)** — correctness bugs, tests against real databases, Native AOT annotations and hygiene,
  dependencies, documentation. Local fixes, no redesign.
- **D2** — infrastructure: who owns the connection scope (unit of work vs DI), nested/joined transactions,
  `DbDataSource`, keyed multi-database, `AddXDataUnitOfWork` resolvable alone, DI composition, interceptor chain with
  `ActivitySource`/`Meter`.
- **D3** — source generation and architecture: generated entity metadata and mappers (`[DataRecord]`) with a
  reflection feature switch, per-reader materializer, structural selector cache, `DataQueryArgsGenerator` to the
  generator standard, generated `CompiledDataQueryExtensions`, data-driven dialects, immutable query builder,
  `NullSemantics` enum.

The analysis this spec rests on (three read-only analyses with probes against SQLite, PostgreSQL 16 and MySQL 8.4,
JIT and Native AOT) uses finding IDs A-* (SQL builder/queries), B-* (mapper/repository), C-* (infrastructure).
"Verified" means reproduced by running code.

## Ground rules (agreed)

- Public NuGet package: no public API removed for lack of in-repo usage; breaking changes allowed and documented in
  `BREAKING-CHANGES.md` `## 10.1.0` (Before/After, **Why**, **Migration**), `MIGRATION.md` and `CHANGELOG.md`.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- No library project references System.Generators.
- "Green" = System.Data builds in Release with 0 warnings (TreatWarningsAsErrors, AnalysisMode=All) and
  System.Data.Tests passes; System.Generators and System.Generators.Tests stay green; the public-API snapshot matches.
- Builds and tests run in the official .NET SDK container (Smart App Control blocks locally built test DLLs).
- Every behaviour change is pinned by a test run RED first; a fix of a SQL result is pinned by a test that executes
  the SQL against SQLite (and, for other dialects, by the integration project).
- Execution: inline, one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-28)

| # | Question | Decision |
|---|---|---|
| D0 | Scope split | Three sub-reviews D1 → D2 → D3 as above. |
| T1 | Real-database tests | SQLite in memory inside System.Data.Tests (always run); new `System.Data.IntegrationTests` (Testcontainers: PostgreSQL, MySQL, SQL Server), run on demand. Oracle verified by SQL text. |
| P1 | Paged total asked during enumeration | `COUNT(*) OVER()` column in the page query; a separate COUNT before opening the reader for DISTINCT/GROUP BY queries and when the page is empty. |
| B1 | Batch insert over the parameter limit | Chunk per dialect; with no active transaction and more than one chunk, the call opens, commits (or rolls back) its own transaction; with an active one, chunks participate. |
| X1 | Expressions not translated exactly | Never silently wrong SQL: translate exactly (simple cases) or throw `NotSupportedException` with a clear message. |

Executor decisions recorded here (no real alternative): compiled-query int slots use spaced sentinels and throw when
arithmetic outside the expression moves a marker; a nullable slot compares with the same semantics as a `== null`
constant; identity retrieval converts through `DataScalarConverter`, reads an Oracle output parameter, uses
`LAST_INSERT_ID()` on MySQL; AOT annotations are placed honestly on the members that still use the reflection mapper
(removed by D3); version 10.1.0.

## Definition of done

1. Green (see ground rules); System.Data.IntegrationTests passes against PostgreSQL, MySQL and SQL Server containers.
2. Every D1 finding listed below is fixed or has a recorded ruling; each behaviour change is pinned by a test.
3. Public-API snapshot committed (baseline from the merge-base, then the reviewed API); every difference documented.
4. The builders, the factory and the joined `Where` overloads no longer carry `[RequiresDynamicCode]`; the members that
   still use the reflection mapper carry accurate `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` and
   `[DynamicallyAccessedMembers]`; a throwaway Native AOT probe (SQLite) runs the fixed scenarios.
5. Version 10.1.0; dependencies slimmed; README rewritten where wrong with compiling samples; BREAKING-CHANGES,
   MIGRATION, CHANGELOG complete; pending-adjustments updated.

## Lot 1 — Test infrastructure

- System.Data.Tests references Microsoft.Data.Sqlite (test-only). A small shared helper opens an in-memory SQLite
  database, creates tables and returns a `DataRepository<T>` / `IDataConnectionScope` wired with `LiteDataSqlBuilder`
  and `DataSqlMapper`.
- One shared fake `DbConnection`/`DbCommand` replaces the 8 hand-rolled fakes where tests do not need a database.
- `PublicApiSnapshotTests` (PublicApiGenerator 11.5.4, test-only), as in System.Handlers.Tests; approved file
  `System.Data.Tests/PublicApi/Xpandables.Data.approved.txt`.
- New project `System.Data.IntegrationTests` (xUnit, Testcontainers.PostgreSql/.MySql/.MsSql, the provider packages),
  in the solution, not part of the default green run; each test class starts one container per class fixture. It runs
  in the SDK container with the Docker socket mounted.

## Lot 2 — SQL builder and queries

- **A-C1** `CompiledDataQuery` plan cache: entries are a reference type published atomically
  (`Interlocked.CompareExchange`); no torn read under concurrency.
- **A-C2** `array.Contains(col)` for enum, nullable and non-`IEquatable` element types: accept the static
  `MemoryExtensions.Contains(ReadOnlySpan<T>, T, IEqualityComparer<T>?)` form when the comparer argument is a null
  constant (unwrap the span conversion as today).
- **A-I11** A `null` inside a `Contains` set: `(col IN (…) OR col IS NULL)` when the configured null semantics make
  `col == null` match nulls; the PostgreSQL array path builds a `T?[]` for nullable element types.
- **A-C3** `BuildCount` with `Distinct()`: `SELECT COUNT(*) FROM (SELECT DISTINCT <server columns> …)`.
- **A-C4** Joins resolve bindings by position (the join's own index), not by entity type; self-joins bind both sides
  correctly. Join aliases are validated as identifiers and must be unique (**A-M4**).
- **A-C5** String `+` (`BinaryExpression` Add with `string.Concat`): a dialect concatenation hook — SQL Server `+`,
  PostgreSQL/Oracle/SQLite `||`, MySQL `CONCAT`.
- **A-I1** Dialect functions: PostgreSQL `Millisecond` = `FLOOR(EXTRACT(MILLISECONDS …))::int % 1000`, `Second` =
  `FLOOR`; `Math.Log` → natural logarithm per dialect (`LN` where `LOG` is base 10), `Math.Log10` per dialect; Oracle
  `CEIL`, `MOD`, `BITAND` (and `|` via `a + b - BITAND(a, b)`), nested `CONCAT` or `||` for three or more arguments;
  SQLite `.Date` comparisons compare `date(col)` with `date(@p)`.
- **A-I2** Case handling: Oracle honours `StringComparison.*IgnoreCase` (`UPPER`); SQLite ordinal `Contains`/
  `StartsWith`/`EndsWith` use `instr`/`substr` (case-sensitive), `LIKE` only for ignore-case.
- **A-I3** `AppendPaging(StringBuilder sql, …, bool hasOrderBy)`: the base passes whether it wrote an ORDER BY; no
  text search. Breaking for custom dialects (protected abstract signature), documented.
- **A-I5** Translation marks parameter-free subtrees in one pre-pass; no per-node `ContainsParameter` walk.
- **A-C6** Identity insert: MySQL `INSERT …; SELECT LAST_INSERT_ID();`; Oracle `RETURNING … INTO :p` with a parameter
  whose `Direction` is `Output` and whose type is the identity column's; SQL Server/PostgreSQL/SQLite unchanged.
- **A-I10** Each builder exposes `MaxParametersPerCommand` and `MaxRowsPerInsert` (SQL Server 2100/1000, PostgreSQL
  65535, MySQL 65535, SQLite 32766, Oracle 65535); Oracle batches use `INSERT ALL INTO … SELECT 1 FROM DUAL` (no
  multi-row `VALUES` before 23ai). Used by the repository (Lot 3).
- **A-I4** Compiled-query int slots: sentinels spaced so that arithmetic on an args member outside the expression tree
  never lands on another slot; an unknown near-sentinel value throws `InvalidOperationException` naming the member.
  A nullable slot bound to null compares like a `null` constant (`IS NULL`).
- **A-I6/A-I7** `[RequiresDynamicCode]` removed from `DataSqlBuilderBase`, the five builders and
  `DataSqlBuilderFactory`; the joined `Where`/`OrWhere`/`WhereNot` overloads build `Expression.Lambda<TDelegate>` and
  lose their annotations. Constant folding keeps `Compile(preferInterpretation: true)` (AOT-safe, documented cost).
- **A-I8** The `decimal` operators are rooted (`[DynamicDependency]` on the query entry points) so a predicate
  `p => p.Price > 15m` works under Native AOT.
- **X1 / A-M3** Exact or exception: `Trim(chars)`/`TrimStart`/`TrimEnd` translated where the dialect supports a trim
  set, else `NotSupportedException`; a `StringComparison` read from a variable or field is evaluated; `enum.ToString()
  == "Name"` compares the column with the enum value; `IndexOf(string, int)` and `Math.Round` with a
  `MidpointRounding` throw `NotSupportedException`.
- **A-M2** `DataSqlBuilderOptions` validated (`IValidateOptions`): `InClauseBatchSize` and
  `CollectionParameterThreshold` > 0.
- **A-M4** `SqlFunctions.Exists(string)` accepts only a constant string (a captured variable throws); MySQL `LIKE`
  escape emitted as `'\\'`.

## Lot 3 — Mapper and repository

- **B-C1** One `ScalarTypes.IsScalar(Type)` used by the mapper and by `DataQuery`'s selector classification: primitives,
  enums, string, Guid, DateTime, DateTimeOffset, DateOnly, TimeOnly, TimeSpan, decimal, byte[], char, Int128, UInt128,
  Half, and their nullable forms. A server-evaluated scalar selector of any expression shape reads ordinal 0. A result
  type that binds no column throws `InvalidOperationException` instead of returning a default instance.
- **B-C2** `SqlQueryResult` carries a projection layout (ordinal range per selector parameter) for multi-parameter
  selectors; the mapper binds each parameter to its range.
- **B-I6** Column resolution: `[Column]` name first, then the property name; `[NotMapped]` excluded — same rule in the
  mapper and the builder (one shared helper over the reflection metadata; D3 replaces it by generated metadata).
- **B-I7** A NULL for a non-nullable constructor parameter throws `InvalidCastException` naming the column and the
  parameter.
- **B-I8** `DataScalarConverter`: enum from decimal/double through the underlying type; `DateTimeOffset` parsed text
  without offset is UTC (`DateTimeStyles.AssumeUniversal`); `DateOnly` from `DateTimeOffset`; every conversion failure
  surfaces as `InvalidCastException` with the inner exception.
- **B-C3** `QueryRawAsync(sql, selector)` always applies the selector client-side.
- **B-C4** `InsertAsync<TIdentity>` converts the returned value with `DataScalarConverter`, reads the Oracle output
  parameter, and throws `InvalidOperationException` when no identity was returned.
- **B-I10** Insert skips columns marked `DatabaseGenerated(Computed)` and `[Timestamp]`.
- **B-I2** `QueryFirst*` requests one row (`limit 1`, `CommandBehavior.SingleRow`), `QuerySingle*` two rows;
  `ExistsAsync` uses `SELECT CASE WHEN EXISTS(…) THEN 1 ELSE 0 END` (a `BuildExists` default interface member on
  `IDataSqlBuilder`, and a `limit` parameter on an internal select entry point).
- **B-I1 / B1** Batch insert chunks by the builder's limits; more than one chunk with no active transaction → the call
  owns a transaction; with an active transaction the chunks participate. `entities` is enumerated once.
- **B-I3 / P1** Paged query: `COUNT(*) OVER()` total read from the first row; a COUNT query before opening the reader
  for DISTINCT/GROUP BY queries or when the page returned no row; the total is available before, during and after
  enumeration. Skip/take-to-page arithmetic uses a new `Pagination.FromSkipTake(int? skip, int? take, long? total)`
  in System.AsyncPaged (additive; recorded in the AsyncPaged CHANGELOG subsection of 10.1.0).
- **B-I9 / C-I7** Interceptors: one `ExecuteInterceptedAsync` helper for reader, scalar and non-query; interceptor
  exceptions are caught and logged, never change the command's outcome, and never call `CommandFailedAsync` for a
  successful command; the reader is disposed if a post-execution step fails; failure callbacks get
  `CancellationToken.None`. The five read loops become one iterator.
- **B-M1** Null checks before dereference in `DataRepository`'s constructor.
- **B-C5 (interim)** The members that reach the reflection mapper carry `[RequiresUnreferencedCode]` and
  `[RequiresDynamicCode]` (interface and implementation), and their type parameters carry
  `[DynamicallyAccessedMembers(PublicConstructors | PublicParameterlessConstructor | PublicProperties)]`; the incorrect
  IL2091 suppression goes. The type-level attributes on `DataRepository`, `DataUnitOfWork` and
  `DataUnitOfWorkFactory` are replaced by member-level ones where members stay reflection-free.

## Lot 4 — Local infrastructure fixes

- **C-I2** `DataConnectionScope.BeginTransaction` (sync) opens the connection like the async overload.
- **C-I3** `DataConnectionFactoryProvider`: `Provider=` is removed from the connection string handed to the provider;
  without a provider name it throws (no silent SqlClient fallback); resolved factories are cached per name.
- **C-I4** `AddXDataRepositoryKeyed` registers a keyed descriptor; the test asserts `ServiceKey`.
- **C-I6** `DataLoggingCommandInterceptor` templates use `-` instead of U+FFFD; `IDataCommandInterceptor.cs` saved as
  UTF-8; tests assert the log output.
- **C-I8** DI extensions annotated consistently (`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`) where they
  register reflection-backed services; `AddXDataSqlServiceAccessorFor` no longer leaks IL3050.

## Lot 5 — Cross-cutting

- **C-I9** Dependencies: `Microsoft.Extensions.Configuration.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`,
  `Microsoft.Extensions.Options` instead of the full `Configuration` and `Logging` packages (breaking for consumers that
  relied on them transitively).
- README: wrong samples fixed and compiled in a scratch project (compiled-query sample with `[DataQueryArgs] partial`,
  unit-of-work sample, broken code fence), `Oracle.ManagedDataAccess.Core`, the `DbProviderFactories.RegisterFactory`
  step, enum storage, per-dialect function notes, the exact-or-exception rule, `UseRelationalNullSemantics` described
  as it behaves.
- Version 10.1.0; BREAKING-CHANGES `## 10.1.0` Xpandables.Data entries; MIGRATION "Migrating to Xpandables.Data
  10.1.0"; CHANGELOG `### Xpandables.Data — System.Data review (D1)`.
- Stale `GlobalSuppressions.cs` entries and `<Pending>` justifications fixed (**B-M2**).

## Breaking changes (to document)

1. `AppendPaging` protected abstract signature gains `hasOrderBy`.
2. Expressions not translated exactly throw `NotSupportedException` (previously wrong SQL).
3. Scalar results for DateOnly/TimeOnly/TimeSpan/byte[]/… and computed selectors return values (previously default);
   a result type binding no column throws.
4. `QueryRawAsync(sql, selector)` always evaluates the selector client-side.
5. `InsertAsync<TIdentity>` converts and throws when no identity is returned; MySQL identity SQL changed.
6. Batch inserts are chunked, with an implicit transaction when needed.
7. String concatenation, `Math.Log`, PostgreSQL Millisecond/Second, Oracle/SQLite case handling change results
   (they were wrong).
8. `DataConnectionFactoryProvider` throws without a provider name; strips `Provider=`.
9. Interceptor exceptions no longer fail the command.
10. `DataScalarConverter` failures are `InvalidCastException`; `DateTimeOffset` text without offset is UTC.
11. Dependencies slimmed to the Abstractions packages.
12. AOT annotations moved from types to members (new IL2026/IL3050 at call sites that were silent before).
13. Insert skips computed and `[Timestamp]` columns.

## Pending adjustments in other libraries (recorded, not done here)

- AspNetCore.Net `DataUnitOfWorkBehavior`: rollback after a failed commit masks the exception; a failed `Result` is
  committed (C-I1); also awaits D2's transaction nesting.
- System.Events `AggregateStore.cs:164,265`: pass `CancellationToken.None` to `RollbackAsync`.
- Projects relying transitively on `Microsoft.Extensions.Configuration`/`.Logging` through Xpandables.Data.
- AotProbe: cover the builder (`BuildSelect`/`BuildCount`), a decimal predicate, the repository and the unit of work.

## Review Focus (for the final reviewer)

1. No change in this lot produces SQL that differs from the C# meaning on any of the five dialects without throwing.
2. A compiled query shared across threads never throws and never binds the wrong slot.
3. A paged query reports the correct total whether it is read before, during or after enumeration, including DISTINCT.
4. A batch insert is all-or-nothing, with or without an ambient transaction.
5. A throwing interceptor never changes the outcome of a command and never leaks a reader.

## Out of scope (D2/D3)

Connection-scope ownership and the two-connection problem (C-C1), nested transactions (C-C2), keyed multi-database
(C-I4b), `AddXDataUnitOfWork` resolvable alone (C-I5), `DbDataSource`, DI builder and file split, interceptor chain and
`ActivitySource`; generated metadata/mappers and the reflection feature switch, per-reader materializer (B-I5),
structural selector cache (B-I4), `DataQueryArgsGenerator` (A-I9), generated `CompiledDataQueryExtensions`, dialect
architecture, immutable `DataQueryBuilder` (A-I12), `NullSemantics` enum, optimistic concurrency by `[Key]`.
