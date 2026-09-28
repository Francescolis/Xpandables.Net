# System.Data (Xpandables.Data) review D1 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's choice: inline execution by the
> plan author, one final whole-branch review). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the correctness bugs of Xpandables.Data found by the analysis (SQL builder, mapper, repository, local
infrastructure), pin every fix with tests that execute SQL against real databases, clean the Native AOT annotations,
slim the dependencies and fix the documentation — release 10.1.0 (part D1 of three).

**Architecture:** Tasks in dependency order on branch `review/system-data`: test infrastructure and API baseline
(0–1); SQL builder fixes (2–8); mapper and repository (9–12); local infrastructure (13); dependencies and docs (14–15);
final verification (16). Each behaviour change is pinned by a test run RED first; SQL results are asserted by
executing the SQL on SQLite (System.Data.Tests) and, for the other dialects, in System.Data.IntegrationTests.

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Microsoft.Data.Sqlite 10.0.x (tests), Testcontainers 4.x
(PostgreSql, MySql, MsSql modules) with Npgsql, MySqlConnector, Microsoft.Data.SqlClient (integration tests only),
PublicApiGenerator 11.5.4 (tests only).

**Spec:** `docs/superpowers/specs/2026-09-28-system-data-d1-correctness-design.md` (binding; finding IDs A-*, B-*, C-*
refer to it and to `scratchpad/data-analysis/report.md`).

## Global Constraints

- Version: System.Data → `10.1.0` (AssemblyVersion/FileVersion `10.1.0.0`). System.AsyncPaged stays 10.1.0 (only an
  additive member). Other projects unchanged.
- Never edit another library except the additive `Pagination.FromSkipTake` in System.AsyncPaged (spec Lot 3); other
  breakages → `docs/superpowers/pending-adjustments.md`.
- No library project references System.Generators.
- Green after every commit (run in the .NET SDK container, `.superpowers/sdd/2026-09-28-system-data-d1-correctness/green.sh`):
  System.Data build 0 warnings; System.Data.Tests all pass (snapshot included); from Task 11 on also System.AsyncPaged
  build and tests.
- Integration tests (`System.Data.IntegrationTests`) run on demand with the Docker socket mounted; required green at
  Tasks 1, 6, 10, 11, 16.
- Public NuGet: every signature/behaviour change listed in BREAKING-CHANGES `## 10.1.0` (Before/After, **Why**,
  **Migration**), MIGRATION ("Migrating to Xpandables.Data 10.1.0"), CHANGELOG (`### Xpandables.Data — System.Data
  review (D1)`).
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; Apache header on new shipped files. Commit
  trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Rule X1 (owner): never silently wrong SQL — translate exactly or throw `NotSupportedException`.
- Execution ruling carried from the Handlers review: the plan specifies each test (name + exact assertion) and the
  implementation shape; the author executes inline with the code in context.

## Review Focus

1. No change produces SQL that differs from the C# meaning on any of the five dialects without throwing.
2. A compiled query shared across threads never throws and never binds the wrong slot.
3. A paged query reports the correct total whether read before, during or after enumeration, including DISTINCT.
4. A batch insert is all-or-nothing, with or without an ambient transaction.
5. A throwing interceptor never changes the outcome of a command and never leaks a reader.

---

### Task 0: Test infrastructure, version, API baseline (Lot 1)

**Files:** `System.Data.Tests/System.Data.Tests.csproj` (Microsoft.Data.Sqlite, PublicApiGenerator, `AssemblyMetadata`
`DataTestsSourceDir`); new `System.Data.Tests/Support/SqliteDb.cs`; new `System.Data.Tests/Support/FakeDb.cs`;
new `System.Data.Tests/PublicApiSnapshotTests.cs` (copy of System.Handlers.Tests' shape, assembly
`typeof(IDataQuery).Assembly`, file `PublicApi/Xpandables.Data.approved.txt`); `System.Data/System.Data.csproj`
(10.1.0); `.gitignore` (received file); `CHANGELOG.md`, `BREAKING-CHANGES.md` (intro names Xpandables.Data).

**Interfaces (Produces):**
- `internal sealed class SqliteDb : IAsyncDisposable` — `static Task<SqliteDb> CreateAsync(params string[] ddl)`;
  `DbConnection Connection`; `IDataConnectionScope Scope`; `LiteDataSqlBuilder Builder`; `DataSqlMapper Mapper`;
  `DataRepository<T> Repository<T>(IDataCommandInterceptor? interceptor = null) where T : class`;
  `Task<List<T>> QueryAsync<T>(SqlQueryResult sql)` (executes through the scope and maps with the mapper);
  `Task<object?> ScalarAsync(string sql)`. Registers `Microsoft.Data.Sqlite.SqliteFactory` once with
  `DbProviders.RegisterIfNotExists`.
- `FakeDb` — one fake `DbConnection`/`DbCommand`/`DbDataReader` family; existing fakes keep working (migration of the
  8 fakes happens opportunistically in the tasks that touch their files).

- [ ] Baseline: container green → record lib warnings (0) and test count (608).
- [ ] Commit 1 (APIBASE): approved file produced from the merge-base code (git archive of `master` in scratch, snapshot
  test added there, run in the container) — "Add the pre-review public-API baseline of Xpandables.Data".
- [ ] Commit 2: test infrastructure + `SqliteDb_RoundTripsARow` (create table, insert via repository, query back) +
  snapshot test + version bump + CHANGELOG subsection; suite green.

### Task 1: Integration test project (Lot 1, T1)

**Files:** new `System.Data.IntegrationTests/System.Data.IntegrationTests.csproj` (xUnit, Testcontainers.PostgreSql,
Testcontainers.MySql, Testcontainers.MsSql, Npgsql, MySqlConnector, Microsoft.Data.SqlClient, ProjectReference
System.Data); `Support/DatabaseFixture.cs` (abstract, one container per class fixture, registers the provider factory,
creates tables from DDL, exposes `Repository<T>()` and `QueryAsync<T>(SqlQueryResult)` like `SqliteDb`);
`PostgreSqlFixture`, `MySqlFixture`, `SqlServerFixture`; `Xpandables.Net.slnx`; an `integration.sh` script in the
workspace (SDK container + `-v /var/run/docker.sock:/var/run/docker.sock`, `TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal`).

- [ ] `RoundTrip_Works` (theory over the three fixtures via three test classes deriving from one abstract test class
  `DialectTests<TFixture>`): insert and read back a row with int, string, decimal, DateTime, Guid, bool, nullable int.
- [ ] Run integration.sh → 3/3; commit "Add the System.Data integration test project".

### Task 2: Compiled queries — atomic plan cache, slot guards (A-C1, A-I4)

**Files:** `System.Data/CompiledDataQuery.cs`, `System.Data/DataQueryArgs.cs`.

Tests (`CompiledDataQueryConcurrencyTests.cs`), RED first:
- `SharedCompiledQuery_ManyThreads_NeverThrows`: static compiled query; 16 tasks × 200 `Bind(...).BuildSelect(builder)`
  on a fresh compiled query per iteration batch; no exception, every SQL identical.
- `ArithmeticOnSlotOutsideTheTree_Throws`: `Skip(a.Value1 + 1).Take(a.Value2)` → `InvalidOperationException` whose
  message names `Value1` (was: silently bound slot 1).
- `NullNullableSlot_MatchesNullRows` (SQLite): compiled `Where(p => p.ParentId == a.Parent)` bound with null returns the
  rows whose ParentId is null (same as the non-compiled `p.ParentId == null`).

Implementation: `Plan` keeps `PlanEntry? _select/_count/_delete` (`sealed class PlanEntry(SqlQueryResult Result)`)
published with `Interlocked.CompareExchange`; int sentinels `int.MinValue + (i + 1) * 65536`; after binding, any int
parameter value within ±32768 of a sentinel that is not an exact marker throws; nullable slots: the translator emits
`(col = @p OR (col IS NULL AND @p IS NULL))` for a nullable slot compared with `==` (and the negation for `!=`).
- [ ] RED → GREEN → full suite → commit "Make compiled query plans thread-safe and guard their slots"; CHANGELOG.

### Task 3: Collections — `Contains` forms and NULL in sets (A-C2, A-I11)

**Files:** `DataSqlBuilderBase.cs` (`GetCollectionContainsOperands`, `TranslateInCollection`),
`SqlParameterBinder.cs` (`BuildTypedArray`), `PostgreDataSqlBuilder.cs` if it overrides the array path.

Tests (`SqlBuilderInCollectionTests.cs` + SQLite), RED first:
- `EnumArrayContains_Translates` (SQLite rows): `Status[] st = [Active]; Where(p => st.Contains(p.Status))` → the
  active rows.
- `NullableIntArrayContains_Translates`: `int?[]` → rows.
- `ListWithNull_MatchesNullRows`: `List<int?> {null, 1}.Contains(p.ParentId)` → rows with ParentId 1 and null.
- `PostgreSqlArray_NullableElements_BuildsNullableArray` (binder unit test): values `{null, 1}` → `int?[]` with a null
  element (was `int[]` with 0).

Implementation: accept the 3-argument static `MemoryExtensions.Contains` when the third argument is a null constant;
split null out of the value set: `(col IN (…) OR col IS NULL)` when the configured null semantics make `col == null`
match nulls (same decision function as `TranslateBinaryExpression`), else drop it; PG arrays use
`Nullable<T>` element type when any value is null or the column type is nullable.
- [ ] RED → GREEN → commit "Translate Contains over enum and nullable arrays and nulls in sets"; CHANGELOG.

### Task 4: Statement shape — COUNT DISTINCT, paging flag, limits, EXISTS (A-C3, A-I3, B-I2 builder side)

**Files:** `DataSqlBuilderBase.cs` (`BuildCount`, select path), the five dialect builders (`AppendPaging`),
`IDataSqlBuilder.cs` (`BuildExists` default interface member).

**Interfaces (Produces):**
- `protected abstract void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)` (replaces the
  3-parameter form; breaking).
- `internal SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query, int? limit)` on
  `DataSqlBuilderBase` (the public `BuildSelect` forwards with `null`).
- `SqlQueryResult BuildExists<TEntity, TResult>(IDataQuery<TEntity, TResult> query)` on `IDataSqlBuilder` (default
  implementation wraps `BuildSelect` as `SELECT CASE WHEN EXISTS (<select>) THEN 1 ELSE 0 END` plus a dialect `FROM DUAL`
  hook for Oracle).

Tests, RED first:
- `DistinctCount_CountsDistinctRows` (SQLite + text for 5 dialects): 4 rows, 3 distinct projections → `BuildCount` = 3.
- `SubquerySourceWithOrderBy_OuterPagingStillOrders` (MsSql, Oracle text): source subquery with ORDER BY, outer
  Skip/Take without OrderBy → outer `ORDER BY (SELECT NULL)` present (MsSql) / valid FETCH (Oracle).
- `Exists_UsesExistsNotCount` (text, 5 dialects) and `Exists_ReturnsTrueAndFalse` (SQLite).
- `SelectWithLimit_EmitsDialectLimit` (5 dialects): `limit: 2` → `TOP (2)` / `LIMIT 2` / `FETCH FIRST 2 ROWS ONLY`,
  combined correctly with an existing Take (the smaller wins).

Implementation: count subquery renders `SELECT DISTINCT <server selector columns>` when `IsDistinct`; the select path
records whether it appended ORDER BY and passes it; `limit` merges with Take (min).
- [ ] RED → GREEN → commit "Count distinct rows, pass the ORDER BY flag to paging, add EXISTS and row limits";
  BREAKING (AppendPaging), CHANGELOG.

### Task 5: Joins and projection layout (A-C4, A-M4 alias, B-C2 layout)

**Files:** `DataSqlBuilderBase.cs` (`BuildParameterBindings`, `AppendJoins`, `BuildSelectColumns`), `IDataSqlBuilder.cs`
(`SqlQueryResult`), `DataQuery.cs` (alias validation at `InnerJoin`/`LeftJoin`), `DataSqlMapper.cs` (multi-selector
plan).

**Interfaces (Produces):** `SqlQueryResult` gains `public IReadOnlyList<int>? ProjectionLayout { get; init; }` — for a
client-evaluated multi-parameter selector, the start ordinal of each parameter's columns (length = parameter count).

Tests, RED first (SQLite):
- `SelfJoin_BindsEachSideToItsAlias`: categories with parents → `ON (t0.ParentId = t1.Id)`, 2 rows.
- `JoinAlias_MustBeAnIdentifier`: `InnerJoin<P>(…, "x; DROP")` → `ArgumentException`; duplicate `t0` → `ArgumentException`.
- `ClientJoinProjection_EachEntityReadsItsOwnColumns`: `(p, o) => Tuple.Create(p, o)` with same column names → person
  Name is the person's, order Name is the order's.

Implementation: bindings resolved by the join's index (left = declared left / base, right = `bindings[i + 1]`); aliases
validated `^[A-Za-z_][A-Za-z0-9_]*$`, unique; client multi-selector selects each binding's columns in order and records
the start ordinals; the mapper's multi-selector plan reads each parameter from its range (scalar parameters read their
start ordinal).
- [ ] RED → GREEN → commit "Bind joins by position and map client join projections by column range"; CHANGELOG.

### Task 6: Dialect expressions — concatenation, functions, case (A-C5, A-I1, A-I2)

**Files:** `DataSqlBuilderBase.cs` (new hooks), the five dialect builders; integration tests.

**Interfaces (Produces, protected virtual on `DataSqlBuilderBase`):** `TranslateConcat(string left, string right)`
(default `CONCAT(l, r)`; Ms `(l + r)`, PG/Oracle/Lite `(l || r)`); `TranslateLog(string operand)` (natural log),
`TranslateLog10(string operand)`, `TranslateCeiling(string operand)`, `TranslateModulo(string l, string r)`,
`TranslateBitwiseAnd/Or(string l, string r)`; `TranslateStringContains/StartsWith/EndsWith` gain a shared
`TranslateLike(string operand, string pattern, bool ignoreCase)` hook and an ordinal hook for SQLite.

Tests, RED first:
- SQLite: `StringConcat_ComparesTheConcatenation` (`p.Name + "!" == "abc!"` → 1 row), `MathLog_IsNatural`
  (`Math.Log(p.Value) > 4.6` with value 100 → row), `DateProperty_ComparesDates` (`p.Created.Date == d` → row),
  `OrdinalContains_IsCaseSensitive` (`"ab"` does not match `"ABC"`), `IgnoreCaseContains_MatchesAnyCase`.
- Integration (PG, MySQL, MsSql): the same five plus `Millisecond_IsTheMillisecondPart` (12.345 s → 345),
  `Second_IsTruncated` (12.745 → 12), `Modulo`, `BitwiseAnd`, `Concat_ThreeParts`.
- Oracle (text): `CEIL`, `LN`, `LOG(10, x)`, `MOD(a, b)`, `BITAND`, `||` concat, `UPPER(...) LIKE UPPER(...)` for
  ignore-case.

Implementation: `TranslateBinaryExpression` routes Add with `Method.DeclaringType == typeof(string)` to
`TranslateConcat`; Math/modulo/bitwise via the hooks; PG Millisecond `CAST(FLOOR(EXTRACT(MILLISECONDS FROM x)) AS integer) % 1000`,
Second `CAST(FLOOR(EXTRACT(SECOND FROM x)) AS integer)`; SQLite `.Date` compare `date(col) = date(@p)`; SQLite ordinal
`instr(col, @p) > 0` / `substr(col, 1, length(@p)) = @p` / `substr(col, -length(@p)) = @p`; Oracle ignore-case `UPPER`.
- [ ] RED → GREEN (unit + integration) → commit "Translate concatenation, math and case per dialect"; BREAKING
  (results change), CHANGELOG.

### Task 7: Exact-or-exception translation, options, raw SQL, translation cost (X1, A-M3, A-M2, A-M4, A-I5)

**Files:** `DataSqlBuilderBase.cs`, dialect builders (trim sets), `DataSqlBuilderOptions.cs` (+ validator),
`SqlFunctions.cs`, `MyDataSqlBuilder.cs` (LIKE escape).

Tests, RED first:
- `TrimChars_Translated` (SQLite `trim(x, 'xy')`, Ms `TRIM('xy' FROM x)`, PG `BTRIM`), `TrimChars_Unsupported_Throws`
  (Oracle multi-char, MySQL multi-char → `NotSupportedException`).
- `StringComparisonFromVariable_IsHonoured` (SQLite: variable `OrdinalIgnoreCase` → matches).
- `EnumToStringComparison_ComparesTheEnumValue` (SQLite rows).
- `IndexOfWithStart_Throws`, `RoundWithMidpointRounding_Throws` (`NotSupportedException`, message names the method).
- `Options_InvalidBatchSizes_Rejected` (`InClauseBatchSize = 0` → `OptionsValidationException` at resolution).
- `ExistsString_FromVariable_Throws`; `MySqlLikeEscape_IsTerminated` (text contains `ESCAPE '\\'`).
- `LongArithmeticChain_TranslatesInLinearTime`: 800-term chain < 50 ms and 1600-term < 4× the 800-term time.

Implementation: exact-or-exception per the spec; a single pre-pass (`ConstantSubtreeFinder`) returns the set of
parameter-free subtrees consulted by `TryEvaluateConstant`.
- [ ] RED → GREEN → commit "Translate exactly or throw; validate options; linear translation"; BREAKING, CHANGELOG.

### Task 8: Native AOT — builders free of dynamic code; decimal operators (A-I6, A-I7, A-I8)

**Files:** `DataSqlBuilderBase.cs`, five builders, `DataSqlBuilderFactory.cs`, `DataQuery.cs` (joined `Where`),
`IDataExtensions.cs` (cascading annotations).

Tests, RED first:
- `Builders_AreNotRequiresDynamicCode` (reflection over the six types and the factory: no `RequiresDynamicCodeAttribute`).
- `JoinedWhereOverloads_AreNotRequiresDynamicCode` (reflection).
- `DecimalOperators_AreRooted` (reflection: `DataQuery.For` carries `DynamicDependencyAttribute` for
  `op_GreaterThan` etc. on `decimal`, or an ILLink descriptor embedded — assert the attribute).
- AOT probe (scratch, Task 16) runs `p => p.Price > 15m` and `Select(p => p.Price * 2)`.

- [ ] RED → GREEN → commit "Drop RequiresDynamicCode from the SQL builders; root decimal operators"; CHANGELOG.

### Task 9: Mapper — scalars, column rules, NULLs, converter (B-C1, B-I6, B-I7, B-I8)

**Files:** new `System.Data/ScalarTypes.cs` (internal), `DataSqlMapper.cs`, `DataQuery.cs`
(`SelectorTranslatabilityVisitor`), `DataScalarConverter.cs`, `DataSqlBuilderBase.cs` (shared column resolution),
new internal `EntityColumns.cs` (one reflection metadata helper for mapper and builder).

Tests (SQLite), RED first:
- `ScalarSelectors_ReturnValues` (theory): `BirthDate` (DateOnly), `Duration` (TimeSpan), `Blob` (byte[]),
  `p.Price * 2`, `SqlFunctions.Count()`, `p.Name.ToUpper()` → the real values.
- `QueryRaw_ScalarTypes` (`QueryRawAsync<DateOnly>`, `<Int128>` from text).
- `TypeBindingNoColumn_Throws` (`InvalidOperationException`).
- `ColumnAttribute_WinsOverPropertyName` (Clash entity: `Name` [Column("full_name")], `Code` [Column("Name")]).
- `NotMapped_IsNeverBound`.
- `NullIntoNonNullableCtorParameter_ThrowsInvalidCast` (message names column and parameter).
- `Converter_EnumFromDecimalAndDouble`, `Converter_DateTimeOffsetTextWithoutOffset_IsUtc`,
  `Converter_DateOnlyFromDateTimeOffset`, `Converter_Failures_AreInvalidCast` (theory).

- [ ] RED → GREEN → commit "Map every scalar, share column rules, fail loudly on unmappable rows"; BREAKING, CHANGELOG.

### Task 10: Repository — raw selectors, identity, computed columns, limits, batches (B-C3, B-C4, A-C6, B-I10, B-I2, A-I10, B-I1, B1)

**Files:** `DataRepository.cs`, `MyDataSqlBuilder.cs`, `OracleDataSqlBuilder.cs`, `DataSqlBuilderBase.cs`
(`MaxParametersPerCommand`, `MaxRowsPerInsert`, insert skips), integration tests.

**Interfaces (Produces, on `DataSqlBuilderBase`):** `public virtual int MaxParametersPerCommand` (Ms 2100, PG 65535,
My 65535, Lite 32766, Oracle 65535) and `public virtual int MaxRowsPerInsert` (Ms 1000, others `int.MaxValue`);
`internal IEnumerable<SqlQueryResult> BuildInsertBatches<T>(IReadOnlyList<T> entities)`.

Tests, RED first:
- SQLite: `QueryRawWithSelector_AppliesItClientSide` (`g => new GView(g.Name.ToUpper(), g.Id)` → "ANN");
  `InsertWithIdentity_ConvertsToTheRequestedType` (`InsertAsync<int>` on INTEGER PRIMARY KEY → int);
  `InsertSkipsComputedAndTimestampColumns`; `QueryFirst_RequestsOneRow` (interceptor sees `LIMIT 1`);
  `QuerySingle_RequestsTwoRows`; `Exists_UsesExists`; `BatchInsert_4000Rows_Succeeds`;
  `BatchInsert_FailingChunk_RollsEverythingBack` (no ambient tx: second chunk violates a unique constraint → 0 rows);
  `BatchInsert_InAmbientTransaction_Participates` (rollback of the ambient tx removes all rows);
  `BatchInsert_EnumeratesOnce`.
- Integration: `InsertWithIdentity_ReturnsTheId` (PG, MySQL, MsSql), `BatchInsert_OverTheParameterLimit` (MsSql 3000
  rows × 3 columns).
- Oracle (text): identity parameter has `Direction = Output`; batch uses `INSERT ALL`.

- [ ] RED → GREEN → commit "Fix identity inserts, raw selectors and row limits; chunk batch inserts"; BREAKING,
  CHANGELOG.

### Task 11: Paged total (P1, B-I3) + `Pagination.FromSkipTake` (System.AsyncPaged)

**Files:** `DataRepository.cs` (`QueryPagedAsync`), `DataSqlBuilderBase.cs` (select with `COUNT(*) OVER()` column),
`System.AsyncPaged/Pagination.cs` (+ test in System.AsyncPaged.Tests, approved API file updated).

Tests, RED first:
- SQLite: `PagedTotal_BeforeDuringAndAfterEnumeration` (Total = 3 in all three moments);
  `PagedTotal_Distinct_UsesASeparateCount`; `PagedTotal_EmptyPage_UsesASeparateCount` (skip beyond the end → total 3).
- AsyncPaged: `FromSkipTake_ComputesPageAndSize` (skip 20, take 10, total 95 → page 3, size 10, total 95, next page
  true); `FromSkipTake_NegativeTotalIsUnknown`.

- [ ] RED → GREEN → commit "Read the paged total from COUNT(*) OVER()"; CHANGELOG (Data + AsyncPaged additive).

### Task 12: Interceptors, read loop, constructor checks, logging text (B-I9, C-I7, B-M1, C-I6)

**Files:** `DataRepository.cs`, `DataLoggingCommandInterceptor.cs`, `IDataCommandInterceptor.cs` (re-encode UTF-8).

Tests, RED first:
- `ThrowingExecutedInterceptor_DoesNotFailTheCommand` (SQLite insert succeeds, row present, no `CommandFailedAsync`
  call, exception logged).
- `ThrowingExecutedInterceptor_DisposesTheReader` (reader disposed flag on a tracking reader).
- `FailureCallback_GetsNoneToken` (cancelled command → callback token is `CancellationToken.None`).
- `Constructor_NullAccessor_ThrowsArgumentNull` (was NRE; the old test codifying NRE is replaced).
- `LoggingInterceptor_WritesReadableText` (captured log contains no U+FFFD; contains " - ").
- `SourceFiles_AreValidUtf8` (reads `IDataCommandInterceptor.cs` bytes from `DataTestsSourceDir/../System.Data`, strict
  UTF-8 decoding succeeds).

- [ ] RED → GREEN → commit "Isolate interceptor failures; one read loop; readable logs"; BREAKING (interceptor
  exceptions), CHANGELOG.

### Task 13: Local infrastructure (C-I2, C-I3, C-I4, C-I8)

**Files:** `DataConnectionScope.cs`, `DataConnectionFactoryProvider.cs`, `DependencyInjection/IDataExtensions.cs`.

Tests, RED first:
- `SyncBeginTransaction_OpensTheConnection` (SQLite unit of work from the factory → `BeginTransaction()` succeeds).
- `ProviderKeyword_IsRemovedFromTheConnectionString` (SQLite `Data Source=:memory:;Provider=Microsoft.Data.Sqlite` →
  opens); `MissingProvider_Throws` (`InvalidOperationException`, no SqlClient fallback); `FactoryIsCachedPerName`.
- `KeyedRepository_IsKeyed` (`ServiceKey == key`, resolves with `GetRequiredKeyedService`).
- `AddXDataSqlServiceAccessorFor_IsAnnotated` (reflection: RUC and RDC present on every DI method that registers a
  reflection-backed service).

- [ ] RED → GREEN → commit "Fix sync transactions, provider resolution and keyed repositories"; BREAKING (provider
  resolution), CHANGELOG.

### Task 14: Dependencies, AOT member annotations, suppressions (C-I9, B-C5 interim, B-M2)

**Files:** `System.Data.csproj`, `System.Data.Tests.csproj` (explicit DI/Logging/Configuration references),
`DataRepository.cs`, `IDataRepository.cs`, `DataUnitOfWork.cs`, `DataUnitOfWorkFactory.cs`, `IDataSqlMapper.cs`,
`GlobalSuppressions.cs`.

Tests:
- `Package_DependsOnAbstractionsOnly` (reads `System.Data.csproj` from the source dir: no `Microsoft.Extensions.Configuration"`
  or `Microsoft.Extensions.Logging"` package reference; Abstractions and Options present).
- `ReflectionMapperMembers_AreAnnotated` (reflection: `QueryAsync<TResult>`, `QueryRawAsync<TResult>`,
  `QueryPagedAsync` carry RUC/RDC; `TData` of `IDataRepository<TData>` carries DAM with PublicConstructors |
  PublicParameterlessConstructor | PublicProperties).
- API snapshot updated (documented).

- [ ] RED → GREEN → commit "Depend on the abstractions packages; annotate the reflection mapper at member level";
  BREAKING, CHANGELOG.

### Task 15: Documentation and pending adjustments

- [ ] README corrected (spec Lot 5 list); every sample compiled in a scratch project in the container.
- [ ] MIGRATION section; CHANGELOG completeness; BREAKING intro.
- [ ] pending-adjustments: AspNetCore.Net `DataUnitOfWorkBehavior` (C-I1), System.Events `AggregateStore` rollback
  token, transitive Configuration/Logging users (grep the solution), AotProbe coverage; solution error diff (merge-base
  vs HEAD) and a row per new error location.
- [ ] Commit "Document the System.Data review (D1)".

### Task 16: Final verification

- [ ] 0-warning build; System.Data.Tests, System.AsyncPaged.Tests, System.Generators.Tests green; integration.sh green.
- [ ] Public-API diff APIBASE → HEAD: only documented changes.
- [ ] Native AOT probe (scratch, SQLite, linux-x64): builder SQL, decimal predicate, repository round trip, paged
  total, batch insert, compiled query → publish, run, report IL warnings (expected only at the reflection-mapper call
  sites) and results.
- [ ] Final whole-branch review (most capable model), one fix pass, then finishing-a-development-branch.
