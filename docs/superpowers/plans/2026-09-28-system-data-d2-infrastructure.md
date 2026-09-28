# System.Data (Xpandables.Data) review D2 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's choice: inline execution by the
> plan author, one final whole-branch review). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make one request use one connection, let transactions nest (join by default, savepoints opt-in, ambient
`System.Transactions` respected), back connections with `DbDataSource`, register a database (or several, keyed) in one
coherent `AddXData` call, and turn command interception into an isolated chain with built-in tracing and metrics —
Xpandables.Data 10.1.0, part D2 of three.

**Architecture:** Tasks in dependency order on branch `review/system-data-d2`: workspace (0); connections (1);
transactions (2–3); scope ownership and the unit of work (4); interception and telemetry (5–6); DI builder and
multi-database (7); cleanup (8); docs (9); final verification (10). Every behaviour change is pinned by a test run RED
first: SQLite in System.Data.Tests, PostgreSQL/MySQL/SQL Server in System.Data.IntegrationTests.

**Tech Stack:** .NET 10 / C# latest, xUnit 2.9.3, Microsoft.Data.Sqlite 10.0.0, Microsoft.Extensions.DependencyInjection
10.0.11 (tests), Testcontainers 4.6 with Npgsql 9.0.3, MySqlConnector 2.4.0, Microsoft.Data.SqlClient 6.1.1 (integration),
PublicApiGenerator 11.5.4; BCL `System.Data.Common.DbDataSource`, `System.Transactions`, `System.Diagnostics.ActivitySource`,
`System.Diagnostics.Metrics.Meter`.

**Spec:** `docs/superpowers/specs/2026-09-28-system-data-d2-infrastructure-design.md` (binding; decisions S1–S5).

## Global Constraints

- Version stays `10.1.0` (unreleased). Other projects unchanged.
- Never edit another library; breakages → `docs/superpowers/pending-adjustments.md`.
- No library project references System.Generators.
- Green after every commit (SDK container, `.superpowers/sdd/2026-09-28-system-data-d2-infrastructure/green.sh`):
  System.Data build 0 warnings; System.Data.Tests all pass (public-API snapshot included).
- Integration tests (`.superpowers/sdd/2026-09-28-system-data-d2-infrastructure/integration.sh`) required green at Tasks
  1, 3, 7 and 10.
- Every public signature/behaviour change listed in BREAKING-CHANGES `## 10.1.0` (Before/After, **Why**, **Migration**),
  MIGRATION ("Migrating to Xpandables.Data 10.1.0"), CHANGELOG (`### Xpandables.Data — System.Data review (D2)`).
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; Apache header on new shipped files; commit trailer
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- No telemetry or log records SQL text or parameter values unless `DataTelemetryOptions.RecordCommandText` is true.
- The plan specifies each test (name + exact assertion) and the implementation shape; the author executes inline.

## Review Focus

1. A DI scope that resolves the unit of work, an injected repository and `unitOfWork.GetRepository<T>()` uses one
   connection — Task 4 `MixedResolution_UsesOneConnection`, Task 7 `Builder_MixedResolution_UsesOneConnection`.
2. An inner participant that rolled back (directly, by disposal, or through a savepoint inside it) is never committed by
   the outer — Task 2 `InnerRollback_OuterCommitThrows_NothingPersisted`, `UncommittedParticipantDisposal_MarksRollbackOnly`,
   Task 3 `SavepointInsideParticipant_RollbackKeepsOuterUsable`.
3. A keyed database never receives another database's scope, SQL builder or interceptors — Task 7
   `KeyedDatabases_AreIsolated`, `KeyedInterceptors_StayWithTheirDatabase`.
4. A throwing interceptor or telemetry listener never changes a command's outcome — Task 5
   `ThrowingInterceptor_IsLogged_NextStillRuns_ResultUnchanged`, Task 6 `ThrowingActivityListener_DoesNotFailTheCommand`.
5. No telemetry records command text unless enabled — Task 6 `CommandText_IsRecordedOnlyWhenEnabled`.

---

### Task 0: Workspace

**Files:** `.superpowers/sdd/2026-09-28-system-data-d2-infrastructure/{progress.md,green.sh,integration.sh}` (git-ignored).

- [ ] Create the workspace with `sdd-workspace`; ledger first line `# SDD ledger — plan: docs/superpowers/plans/2026-09-28-system-data-d2-infrastructure.md`.
- [ ] Copy `green.sh` and `integration.sh` from the D1 workspace, replacing `W=` with the D2 workspace path.
- [ ] Run `green.sh` → Expected: System.Data 0 warnings, System.Data.Tests 729/729. No commit (workspace is ignored).

### Task 1: `DbDataSource`-backed connections (S3)

**Files:** `System.Data/DataConnectionFactory.cs`, `System.Data/DataConnectionFactoryProvider.cs`; tests
`System.Data.Tests/DataConnectionDataSourceTests.cs`, `System.Data.IntegrationTests/DataSourceTests.cs`.

**Interfaces — Produces:**
- `public DataConnectionFactory(DbDataSource dataSource, SqlDialect dialect)` (borrowed, never disposed);
- existing `DataConnectionFactory(string providerInvariantName, string connectionString[, SqlDialect dialect])` builds
  `DbProviders.GetFactory(name).CreateDataSource(connectionString)` and owns it;
- `DataConnectionFactory : IDisposable, IAsyncDisposable` (disposes an owned data source only);
- `public DbDataSource DataSource { get; }`.

- [ ] RED tests (SQLite, `SqliteFactory.Instance.CreateDataSource("Data Source=:memory:")`):
  - `DataSourceFactory_CreatesConnectionsFromTheDataSource` — `CreateConnection().ConnectionString == dataSource.ConnectionString`, `CreateOpenConnection().State == Open`, `factory.DataSource` is the given instance;
  - `DataSourceFactory_DoesNotDisposeABorrowedDataSource` — after `factory.Dispose()`, `dataSource.CreateConnection()` still works;
  - `ConnectionStringFactory_OwnsItsDataSource` — `new DataConnectionFactory("Microsoft.Data.Sqlite", cs)` exposes a `DataSource` whose `ConnectionString == cs`, and disposing the factory disposes it (`CreateConnection` on it afterwards throws `ObjectDisposedException`, or — if the provider's default data source does not track disposal — ruling);
  - `FactoryProvider_UsesTheDataSourcePath` — `DataConnectionFactoryProvider.GetFactory("Db")` returns a factory whose `DataSource.ConnectionString` has no `Provider=`.
- [ ] Integration (PostgreSQL only): `NpgsqlDataSource_BackedFactory_RunsARepository` — `new DataConnectionFactory(NpgsqlDataSource.Create(cs), SqlDialect.PostgreSql)` → scope factory → repository insert + query round trip.
- [ ] GREEN: convert the primary constructor to explicit constructors; `CreateConnection` → `DataSource.CreateConnection()`; `CreateOpenConnection(Async)` → `DataSource.OpenConnection(Async)`; `ConnectionString` → `DataSource.ConnectionString`; the provider creates factories through the `(name, cs)` constructor.
- [ ] Commit "Back connection factories with DbDataSource"; CHANGELOG line; BREAKING row (ConnectionString comes from the data source).

### Task 2: Joined transactions, explicit states, isolation default (S2 core)

**Files:** `System.Data/DataTransaction.cs`, new internal `System.Data/DataTransactionParticipant.cs`,
`System.Data/DataConnectionScope.cs`, `System.Data/IDataConnectionScope.cs`, `System.Data/IDataUnitOfWork.cs`,
`System.Data/DataUnitOfWork.cs`; tests `System.Data.Tests/DataTransactionNestingTests.cs`.

**Interfaces — Produces:**
- `DataTransaction.IsRollbackOnly { get; }` (public); internal `void MarkRollbackOnly()`;
- `DataTransaction.CommitAsync/Commit` on a rollback-only transaction: rolls back, then throws
  `InvalidOperationException("The transaction was rolled back because an inner transaction rolled back.")`;
- a second commit/rollback throws `InvalidOperationException` naming the current state (committed / rolled back);
- `internal sealed class DataTransactionParticipant(DataTransaction outer) : IDataTransaction` — `DbTransaction`,
  `IsolationLevel` from the outer; `Commit` no-op; `Rollback`/uncommitted disposal → `outer.MarkRollbackOnly()`;
- every `BeginTransaction(Async)` default parameter → `IsolationLevel isolationLevel = IsolationLevel.Unspecified`
  (scope, unit of work, interfaces);
- joining with a specific level ≠ outer level → `InvalidOperationException`.

- [ ] RED tests (SQLite, table `Notes(Id, Text)`, repository on the scope):
  - `InnerCommit_OuterCommit_Persists`;
  - `InnerRollback_OuterCommitThrows_NothingPersisted` (row count 0 after the throw);
  - `UncommittedParticipantDisposal_MarksRollbackOnly`;
  - `JoinedTransaction_IsTheOuterDbTransaction` (`participant.DbTransaction` same instance; `scope.CurrentTransaction` is the outer);
  - `JoinWithDifferentIsolation_Throws` (outer `Serializable`, inner `ReadUncommitted`);
  - `SecondCommit_Throws_NamingTheState`;
  - `DefaultIsolation_IsUnspecified` (reflection: default value of the `isolationLevel` parameter of `IDataConnectionScope.BeginTransactionAsync` is `Unspecified`).
- [ ] GREEN: `DataConnectionScope.BeginTransaction(Async)` returns a participant when `_currentTransaction` is active; states as an enum field in `DataTransaction`.
- [ ] API snapshot reviewed; commit "Join nested transactions; explicit transaction states"; BREAKING rows (join, default isolation, second commit); CHANGELOG.

### Task 3: Savepoints, ambient `System.Transactions`, batch-insert rollback (S2 rest)

**Files:** `System.Data/IDataConnectionScope.cs`, `System.Data/DataConnectionScope.cs`, new internal
`System.Data/DataSavepoint.cs` and `System.Data/AmbientTransactionParticipant.cs`, `System.Data/DataRepository.cs`
(batch insert); tests `System.Data.Tests/DataSavepointTests.cs`, `System.Data.IntegrationTests/TransactionTests.cs`.

**Interfaces — Consumes:** Task 2 `DataTransaction`, `DataTransactionParticipant`. **Produces:**
- `IDataConnectionScope.BeginSavepointAsync(string? name = null, CancellationToken cancellationToken = default)` and
  `BeginSavepoint(string? name = null)`: default interface members throwing `NotSupportedException`; implemented by
  `DataConnectionScope`;
- `DataSavepoint : IDataTransaction` (internal) — `Commit` → `DbTransaction.Release(name)`, `Rollback` →
  `DbTransaction.Rollback(name)`; names `xp_sp_{n}`; without an active transaction `BeginSavepoint(Async)` returns
  `BeginTransaction(Async)`'s result;
- `AmbientTransactionParticipant : IDataTransaction` (internal) — returned by `BeginTransaction(Async)` when
  `Transaction.Current` is not null and no local transaction is active; `Commit` no-op; `Rollback` →
  `Transaction.Current.Rollback()`; `DbTransaction` throws `InvalidOperationException`;
- `DataRepository.InsertAsync(IEnumerable)` owns a transaction only when neither a local nor an ambient one exists; a
  rollback that throws is traced and the original exception rethrown.

- [ ] RED tests (SQLite):
  - `Savepoint_RollbackUndoesOnlyItsWork_OuterCommits` (insert A, savepoint, insert B, rollback savepoint, commit → only A);
  - `Savepoint_Commit_KeepsItsWork`;
  - `SavepointInsideParticipant_RollbackKeepsOuterUsable` (outer → participant → savepoint rolled back → outer commit succeeds);
  - `Savepoint_WithoutTransaction_StartsOne`;
  - `AmbientTransaction_BeginReturnsAParticipant` (inside `new TransactionScope(TransactionScopeAsyncFlowOption.Enabled)`: `BeginTransaction()` does not throw, `scope.HasActiveTransaction` stays false, participant `DbTransaction` throws);
  - `BatchInsert_FailingRollback_KeepsTheOriginalException` (fake transaction whose rollback throws → the original `DbException` surfaces).
- [ ] Integration (PG, MySQL, SQL Server via `DialectTests`): `JoinedTransaction_InnerRollback_NothingPersisted`, `Savepoint_PartialRollback`; SQL Server only: `TransactionScope_Commit_And_Rollback` (a repository insert inside `TransactionScope` persists after `Complete()`, disappears without it).
- [ ] GREEN, API snapshot, commit "Add savepoints; respect ambient System.Transactions"; BREAKING/CHANGELOG; integration green.

### Task 4: Container-owned scope and the unit of work (S1, C-C1, C-I5, C-M3)

**Files:** `System.Data/DataUnitOfWork.cs`, `System.Data/DataUnitOfWorkFactory.cs`,
`System.Data/DependencyInjection/IDataExtensions.cs` (unit-of-work registrations); tests
`System.Data.Tests/DataUnitOfWorkScopeTests.cs`.

**Interfaces — Produces:**
- `public DataUnitOfWork(IDataConnectionScope connectionScope, IDataSqlServiceAccessor sqlServiceAccessor,
  IDataCommandInterceptor? interceptor = null)` — borrows the scope; `Dispose` never disposes a borrowed scope;
- the `(IDataConnectionScopeFactory, …)` constructor keeps owning the scope it creates;
- `DataUnitOfWorkFactory.Create(Async)` creates a scope and passes it to a unit of work that owns it (internal
  constructor flag `ownsScope`);
- `GetRepository<T>` detects a disposed repository through `IDisposableCheck`;
- `AddXDataUnitOfWork()` registers `IDataUnitOfWork` scoped with the lambda
  `sp => new DataUnitOfWork(sp.GetRequiredService<IDataConnectionScope>(), sp.GetRequiredService<IDataSqlServiceAccessor>(), sp.GetService<IDataCommandInterceptor>())`,
  and `TryAdd`s the scope factory and the scoped scope, so it resolves given only a connection factory and an accessor.

- [ ] RED tests (real `ServiceCollection`, SQLite shared-cache in-memory database `Data Source=d2;Mode=Memory;Cache=Shared` kept alive by an open keeper connection):
  - `MixedResolution_UsesOneConnection` — in one DI scope, `unitOfWork.ConnectionScope`, the injected `IDataRepository<Note>`'s scope and `GetRepository<Note>()`'s scope are the same instance; an insert through the injected repository inside `unitOfWork.BeginTransactionAsync()` then rollback leaves 0 rows;
  - `UnitOfWorkDisposal_DoesNotDisposeTheContainerScope`;
  - `ScopeDisposal_RollsBackAnOpenTransaction` (DI scope disposed with a transaction still active → the insert is gone);
  - `UnitOfWorkFactory_OwnsItsScope` (disposing the unit of work closes its connection);
  - `AddXDataUnitOfWork_ResolvesAlone` (connection factory + accessor + `AddXDataUnitOfWork()` → resolves);
  - `GetRepository_ReplacesADisposedRepository`.
- [ ] GREEN, API snapshot, commit "Share the container's scope with the unit of work"; BREAKING (DI unit of work borrows the scope); CHANGELOG; pending rows for System.Events/AspNetCore.Net if their builds change (build them).

### Task 5: Interceptor chain (S5 part 1)

**Files:** new `System.Data/DataCommandInterceptorChain.cs`, new `System.Data/DataTelemetryOptions.cs` (public sealed,
`bool RecordCommandText`, default false), `System.Data/DependencyInjection/IDataExtensions.cs` (interceptor, repository
and unit-of-work registrations), `System.Data/DataRepository.cs` (`NotifyAsync` cancellation level); tests
`System.Data.Tests/DataCommandInterceptorChainTests.cs`.

**Interfaces — Produces:**
- `public sealed partial class DataCommandInterceptorChain(IEnumerable<IDataCommandInterceptor> interceptors,
  ILogger<DataCommandInterceptorChain>? logger = null, DataTelemetryOptions? telemetry = null) : IDataCommandInterceptor`;
- `public DataTelemetryOptions Telemetry { get; }` (used by Task 6);
- each callback runs every interceptor in order, isolated; failure → `LoggerMessage` warning (EventId 10) with interceptor
  type, operation, entity; `OperationCanceledException` → `Debug` (EventId 11); no logger → `Trace.TraceWarning`;
- `AddXDataCommandInterceptor<T>()` → `TryAddEnumerable(ServiceDescriptor.Singleton<IDataCommandInterceptor, T>())` and
  registers `DataCommandInterceptorChain` as a singleton (from `GetServices<IDataCommandInterceptor>()`); the chain is
  never itself registered as `IDataCommandInterceptor`. Every repository and unit-of-work registration switches to a
  factory lambda passing `sp.GetService<DataCommandInterceptorChain>()` — resolving `IDataCommandInterceptor` directly
  would inject only the last registered one. `AddXDataCommandInterceptor()` (logging) adds `DataLoggingCommandInterceptor`
  the same way; no default no-op interceptor.

- [ ] RED tests:
  - `Chain_RunsInRegistrationOrder`;
  - `ThrowingInterceptor_IsLogged_NextStillRuns_ResultUnchanged` (SQLite insert returns 1; captured logger has one Warning with EventId 10; second interceptor called);
  - `CancelledInterceptor_IsLoggedAtDebug`;
  - `AddInterceptor_Adds_NotReplaces` (two `AddXDataCommandInterceptor<T>` calls → both run for a repository resolved from the container);
  - `EmptyChain_RunsTheCommand`.
- [ ] GREEN, API snapshot, commit "Run interceptors as an isolated chain"; BREAKING (adds instead of replacing); CHANGELOG.

### Task 6: Telemetry (S5 part 2)

**Files:** new `System.Data/DataTelemetry.cs` (internal static: `ActivitySource`, `Meter`, histogram);
`System.Data/DataRepository.cs`
(`ExecuteInterceptedAsync`); tests `System.Data.Tests/DataTelemetryTests.cs`.

**Interfaces — Consumes:** Task 5 `DataCommandInterceptorChain.Telemetry`, `DataTelemetryOptions`. **Produces:** source/meter name
`"Xpandables.Data"`; histogram `db.client.operation.duration` (unit `s`); tags `db.system.name`
(`microsoft.sql_server`, `postgresql`, `mysql`, `oracle.db`, `sqlite`), `db.operation.name`, `db.collection.name`,
`error.type`; `db.query.text` only when `RecordCommandText`.

- [ ] RED tests (SQLite, listeners filtered on source/meter name `Xpandables.Data`):
  - `EachCommand_EmitsOneClientSpan_WithTheAttributes`;
  - `EachCommand_RecordsOneDuration`;
  - `FailedCommand_SetsErrorType` (span status `Error`, `error.type` = exception type full name);
  - `CommandText_IsRecordedOnlyWhenEnabled`;
  - `ThrowingActivityListener_DoesNotFailTheCommand` (`ActivityStarted` throws → insert still returns 1).
- [ ] GREEN: start/stop wrapped in try/catch (traced); `StartActivity` only when `HasListeners()`; histogram only when `Enabled`; command text read from `(_interceptor as DataCommandInterceptorChain)?.Telemetry.RecordCommandText ?? false`.
- [ ] API snapshot, commit "Trace and measure commands with ActivitySource and Meter"; CHANGELOG; README note deferred to Task 9.

### Task 7: DI builder and multi-database; extensions split (S4)

**Files:** split `System.Data/DependencyInjection/IDataExtensions.cs` into `IDataExtensions.Connections.cs`,
`.SqlServices.cs`, `.Repositories.cs`, `.UnitOfWork.cs`, `.Interceptors.cs`, `.Builder.cs` (partial static class, same
name); new `System.Data/DependencyInjection/DataBuilder.cs`; tests `System.Data.Tests/DataBuilderTests.cs`,
integration `System.Data.IntegrationTests/BuilderTests.cs`.

**Interfaces — Consumes:** Tasks 1, 4, 5, 6. **Produces:**
- `public static IServiceCollection AddXData(this IServiceCollection services, Action<DataBuilder> configure)` and
  `AddXData(this IServiceCollection services, string key, Action<DataBuilder> configure)` — both
  `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` (they register the reflection mapper);
- `public sealed class DataBuilder` with `UseDataSource(DbDataSource, SqlDialect)`, `UseSqlServer/UsePostgreSql/UseMySql/UseOracle/UseSqlite(string connectionString)`,
  `UseConnectionStringName(string name)`, `ConfigureSqlBuilder(Action<DataSqlBuilderOptions>)`,
  `AddRepository<TData>()`, `AddRepository<TService, TImplementation>()`, `AddInterceptor<TInterceptor>()`,
  `AddLogging(Action<DataCommandInterceptorOptions>? configure = null)`, `ConfigureTelemetry(Action<DataTelemetryOptions>)`,
  each returning the builder;
- per database (keyed with `key` when given, through `AddKeyed*` and `(sp, k) =>` lambdas): connection factory, scope
  factory, scoped scope, accessor (builder from the dialect via `DataSqlBuilderFactory`), scoped unit of work,
  repositories, interceptor chain (keyed interceptors only), telemetry options; exactly one `Use…` required
  (`InvalidOperationException` otherwise);
- flat methods keep their signatures and route through the shared private registration helpers.

- [ ] RED tests (real container, SQLite shared-cache databases):
  - `Builder_RegistersAResolvableDatabase` (unit of work, repository, scope resolve; insert + query);
  - `Builder_MixedResolution_UsesOneConnection`;
  - `KeyedDatabases_AreIsolated` (write through key "a" invisible through key "b"; `GetRequiredKeyedService<IDataSqlServiceAccessor>("b").DataSqlBuilder` matches b's dialect);
  - `KeyedInterceptors_StayWithTheirDatabase`;
  - `Builder_WithoutUse_Throws`;
  - `FlatRegistrations_StillResolve` (the D1 README DI sample, SQLite).
- [ ] Integration: `Builder_OnEachDialect_RoundTrips` (PG/MySQL/SQL Server via `UseDataSource`).
- [ ] GREEN, API snapshot, commit "Register databases with AddXData; split the DI extensions"; CHANGELOG; integration green.

### Task 8: Cleanup (C-M1, C-M4)

**Files:** `System.Data/DbProviders.cs`, `System.Data/IDataConnectionScopeFactory.cs`, `System.Data/DataConnectionScopeFactory.cs`.

- [ ] RED tests: `RegisterIfNotExists_IsRaceFree` (32 parallel registrations of the same name → exactly one returns true, no exception); `TryGetFactory_AnnotatesNotNullWhen` (reflection: `NotNullWhenAttribute(true)` on the `out` parameter).
- [ ] GREEN: registration under a lock (or `DbProviderFactories.TryGetFactory` + catch of the duplicate-registration `ArgumentException`); `[NotNullWhen(true)]`; scope-factory docs say `CreateScope` is lazy and `CreateOpenScope` opens.
- [ ] Commit "Fix provider registration races and scope factory docs"; CHANGELOG.

### Task 9: Documentation

- [ ] README: "Unit of Work and Transactions" (container-owned scope, joining, rollback-only, savepoints, `TransactionScope`, one command at a time per scope), "Dependency Injection" (`AddXData`), new "Multiple databases" and "Telemetry" sections; samples compiled in the container scratch project.
- [ ] BREAKING-CHANGES intro mentions D2; MIGRATION rows for the six spec breaking changes; CHANGELOG subsection complete.
- [ ] pending-adjustments: AspNetCore.Net `DataUnitOfWorkBehavior` (nesting composes now; failed `Result` still committed), System.Events stores (build them; one row per new error location), AotProbe coverage.
- [ ] Commit "Document the System.Data review (D2)".

### Task 10: Final verification

- [ ] 0-warning builds; System.Data.Tests, System.AsyncPaged.Tests, System.Generators.Tests green; integration green.
- [ ] Public-API diff (merge-base → HEAD) — only documented changes.
- [ ] Native AOT probe (scratch, SQLite, linux-x64): `AddXData` registration, a joined transaction with a savepoint, telemetry listeners → publish, run, report IL warnings and results.
- [ ] Final whole-branch review (most capable model) with this plan's Review Focus; one fix pass; finishing-a-development-branch.
