# System.Data (Xpandables.Data) review, part D2 — infrastructure — design

Date: 2026-09-28 · Branch: `review/system-data-d2` · Target version: **10.1.0** (Xpandables.Data, still unreleased)

## Goal

Second of the three System.Data sub-reviews (D1 correctness — merged; **D2 infrastructure — this spec**; D3 source
generation and architecture). D2 fixes how connections, scopes, transactions, units of work, DI registrations and
command interception fit together:

- one request uses one connection (C-C1: today the unit of work opens a second one);
- units of work and stores compose instead of throwing on a second `BeginTransaction` (C-C2);
- connections come from the BCL's `DbDataSource`;
- a database — or several, keyed — is registered in one coherent call;
- interceptors form an isolated chain, with built-in OpenTelemetry-style tracing and metrics.

It also settles the D2 items the D1 final review declined to judge: ambient `System.Transactions` enlistment, one
command at a time per scope (MARS), and `ILogger` instead of `Trace` for interceptor failures.

Finding IDs (C-*) refer to the infrastructure analysis the D1 spec rests on.

## Ground rules (agreed, unchanged from D1)

- Public NuGet package: no public API removed for lack of in-repo usage; breaking changes allowed and documented in
  `BREAKING-CHANGES.md` `## 10.1.0`, `MIGRATION.md` and `CHANGELOG.md`.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- No library project references System.Generators.
- "Green" = System.Data builds in Release with 0 warnings and System.Data.Tests passes; System.Generators(.Tests)
  stay green; the public-API snapshot matches; System.Data.IntegrationTests passes (PostgreSQL, MySQL, SQL Server).
- Builds and tests run in the official .NET SDK container.
- Every behaviour change is pinned by a test run RED first.
- Execution: inline, one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-28)

| # | Question | Decision |
|---|---|---|
| S1 | Who owns the connection scope | The DI container: one scoped `IDataConnectionScope` per DI scope, shared by the unit of work and every repository. |
| S2 | Beginning a transaction while one is active | Join the outer one (inner commit no-op, inner rollback marks rollback-only); savepoints opt-in through a separate API. |
| S3 | Connections | `IDataConnectionFactory` stays, backed by a `DbDataSource` (provider default or user-supplied). |
| S4 | DI surface | A builder per database (`AddXData`, keyed `AddXData(key, …)`), flat methods kept and routed through it; the extensions file split by concern. |
| S5 | Interception and telemetry | An ordered, isolated interceptor chain logging failures with `ILogger`; built-in `ActivitySource`/`Meter` named `Xpandables.Data`. |

## Section 1 — Connections and scope ownership (C-C1, Q1, Q2)

- `DataConnectionFactory` wraps a `DbDataSource`:
  - new constructor `DataConnectionFactory(DbDataSource dataSource, SqlDialect dialect)`;
  - the existing `(providerInvariantName, connectionString)` constructor builds
    `DbProviders.GetFactory(provider).CreateDataSource(connectionString)` (the dialect comes from the provider name,
    as today);
  - `CreateConnection` / `CreateConnectionAsync` → `DbDataSource.CreateConnection()`; `CreateOpenConnection(Async)` →
    `OpenConnection(Async)`; `ConnectionString` → `DbDataSource.ConnectionString`; `ProviderInvariantName` kept;
  - the factory owns and disposes a data source it built, never one it was given.
- `DataConnectionFactoryProvider` (named connection strings) creates its factories through the same constructor.
- One scope per DI scope: `IDataConnectionScope` registered scoped from `IDataConnectionScopeFactory.CreateScope()`
  (opened lazily), disposed by the container. A transaction still active at disposal is rolled back (today's
  behaviour, now tested).
- `DataUnitOfWork`:
  - new constructor `DataUnitOfWork(IDataConnectionScope scope, IDataSqlServiceAccessor accessor,
    IDataCommandInterceptor? interceptor = null)` that borrows the scope (never disposes it);
  - the existing `(IDataConnectionScopeFactory, …)` constructor stays for code outside DI and owns the scope it creates;
  - DI registers the unit of work with an explicit factory lambda (both constructors have three parameters; the
    container cannot choose);
  - `GetRepository<T>()` creates repositories on the unit of work's scope, so a repository obtained from the unit of
    work and one injected directly share one connection;
  - disposal detection through `IDisposableCheck` instead of provoking and catching `ObjectDisposedException` (C-M3).
- `DataUnitOfWorkFactory` (outside DI) creates a scope and a unit of work that owns it.
- The repository registrations that take a scope factory (`AddXDataRepository<T>(Func<IServiceProvider,
  IDataConnectionScope>)`) keep giving a repository its own connection; the README says so.
- One command at a time per scope (an ADO.NET connection is not thread-safe; MARS is provider-specific): documented,
  not enforced. The paged-query design of D1 (COUNT never overlaps the page reader) is unchanged.

Tests: the unit of work and an injected repository resolved in one DI scope write inside the same transaction
(SQLite: before the fix, "database is locked" or a write outside the rollback); scope disposal rolls back an open
transaction; a `DbDataSource`-backed factory (SQLite) and, in the integration project, an `NpgsqlDataSource`.

## Section 2 — Nested transactions and ambient `System.Transactions` (C-C2, Q3)

- `IDataConnectionScope.BeginTransaction(Async)` while a transaction is active returns a **participant** over the same
  `DbTransaction`:
  - participant `Commit(Async)` does nothing (the outer transaction commits);
  - participant `Rollback(Async)` — or disposing a participant that was not committed — marks the outer transaction
    **rollback-only**;
  - the outer `Commit(Async)` of a rollback-only transaction rolls back and throws `InvalidOperationException`
    ("an inner transaction rolled back");
  - `CurrentTransaction` stays the outer transaction.
- Isolation level: the default of every `BeginTransaction(Async)` parameter becomes `IsolationLevel.Unspecified` (the
  provider's default; breaking for callers that relied on the implicit `ReadCommitted`). A participant requesting a
  specific level different from the outer transaction's throws `InvalidOperationException`.
- Savepoints, opt-in: `IDataConnectionScope.BeginSavepointAsync(string? name = null, CancellationToken)` and
  `BeginSavepoint(string? name = null)` (default interface members implemented by `DataConnectionScope`):
  - inside an active transaction, `DbTransaction.Save(name)`; with none, it behaves exactly like
    `BeginTransaction(Async)` (the handle is a new outer transaction: `Commit` commits, `Rollback` rolls back);
  - handle `Commit` → `Release(name)`; `Rollback` → `Rollback(name)`; the outer transaction can still commit;
  - not gated on `DbTransaction.SupportsSavepoints` (SqlClient and MySqlConnector report false): a provider without
    savepoints throws from `Save` (corrected in D4);
  - generated names `xp_sp_{n}` when none is given.
- Ambient `System.Transactions`: when `Transaction.Current` is not null, the connection enlists on open; then
  `BeginTransaction(Async)` returns a participant of the ambient transaction (`Commit` no-op; `Rollback` →
  `Transaction.Current.Rollback()`; `DbTransaction` throws `InvalidOperationException`, there is no local one), and the
  batch insert of D1 treats the ambient transaction as the caller's (no owned transaction).
- `IDataUnitOfWork.BeginTransaction(Async)` follows the scope (join / ambient).
- `DataTransaction` states made explicit (active, committed, rolled back, rollback-only, disposed); a second
  commit or rollback throws `InvalidOperationException` with the state (C-M5).

Tests: SQLite — join (inner commit + outer commit persists; inner rollback → outer commit throws, nothing persisted),
dispose-without-commit of a participant, savepoint partial rollback, isolation mismatch throws; integration — join and
savepoints on PostgreSQL, MySQL and SQL Server; `TransactionScope` on SQL Server (commit and rollback).

## Section 3 — DI builder and multi-database (Q5, Q7, Q8, C-I4b, C-I5, C-M7)

- `services.AddXData(Action<DataBuilder> configure)` registers the default database;
  `services.AddXData(string key, Action<DataBuilder> configure)` registers one keyed by `key`.
- Per database: `IDataConnectionFactory` (singleton), `IDataConnectionScopeFactory` (singleton),
  `IDataConnectionScope` (scoped), `IDataSqlServiceAccessor` (singleton; SQL builder derived from the dialect —
  the single source of truth, Q8), `IDataUnitOfWork` (scoped), the repositories added, the interceptor chain and
  telemetry. A keyed database registers every one of them keyed, and its unit of work and repositories receive the
  keyed scope. Registrations use explicit factory lambdas (no `ActivatorUtilities`).
- `DataBuilder` (sealed):
  - `UseDataSource(DbDataSource dataSource, SqlDialect dialect)`;
  - `UseSqlServer / UsePostgreSql / UseMySql / UseOracle / UseSqlite(string connectionString)` — the provider is
    resolved by its invariant name (registered through `DbProviderFactories`);
  - `UseConnectionStringName(string name)` — read from `IConfiguration` through `DataConnectionFactoryProvider`
    (`Provider=` required, D1);
  - `ConfigureSqlBuilder(Action<DataSqlBuilderOptions>)`;
  - `AddRepository<TData>()`, `AddRepository<TService, TImplementation>()`;
  - `AddInterceptor<TInterceptor>()`, `AddLogging(Action<DataCommandInterceptorOptions>?)`,
    `ConfigureTelemetry(Action<DataTelemetryOptions>)`;
  - exactly one `Use…` call is required; `AddXData` throws `InvalidOperationException` otherwise.
- Flat methods: every existing `AddXData*` extension keeps its signature and behaviour and shares the builder's
  registration code; `AddXDataUnitOfWork()` becomes resolvable on its own given a connection factory (C-I5).
- `DependencyInjection/IDataExtensions.cs` (1 073 lines) is split into partial files by concern (connections, SQL
  services, repositories, unit of work, interceptors, builder); the class name stays.
- AOT: builder methods that register the reflection mapper, repositories or units of work carry
  `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` as the flat ones do (D1).

Tests: a real `ServiceCollection` over SQLite resolves the unit of work, repositories and scope from `AddXData`; two
keyed SQLite databases stay isolated (a write through one is invisible through the other); the C-C1 regression through
the builder; `AddXData` without `Use…` throws.

## Section 4 — Interceptor chain and telemetry (Q6, D1 declined items)

- `DataCommandInterceptorChain : IDataCommandInterceptor` (public, sealed) runs every registered
  `IDataCommandInterceptor` in registration order; each call is isolated — an exception is logged through
  `ILogger<DataCommandInterceptorChain>` (source-generated `LoggerMessage`: interceptor type, operation, entity; no SQL,
  no values), or `Trace` when no logger is available, and the next interceptor still runs.
- The repository receives the chain; D1's `NotifyAsync` isolation stays as a backstop for hand-built interceptors.
- `AddXDataCommandInterceptor<T>()` and `DataBuilder.AddInterceptor<T>()` **add** to the chain (`TryAddEnumerable`)
  instead of replacing the single interceptor (breaking). The default no-op interceptor is no longer registered; an
  empty chain costs nothing.
- Telemetry built into the repository's single execution path (`ExecuteInterceptedAsync`):
  - `ActivitySource("Xpandables.Data")`: one `Client` span per command, started only when a listener exists;
  - `Meter("Xpandables.Data")`: histogram `db.client.operation.duration` (seconds), recorded only when enabled;
  - attributes per the OpenTelemetry database conventions: `db.system.name` (`microsoft.sql_server`, `postgresql`,
    `mysql`, `oracle.db`, `sqlite`), `db.operation.name` (the `DataCommandOperationType`), `db.collection.name` (the
    entity type name), `error.type` on failure;
  - `db.query.text` only when `DataTelemetryOptions.RecordCommandText` is true (off by default: the text can carry
    data).
- `DataLoggingCommandInterceptor` stays opt-in.

Tests: chain order; a throwing interceptor logged (captured `ILogger`), the next one still called, the command's result
unchanged; an `ActivityListener` sees one span per command with the attributes; a `MeterListener` sees one measurement;
no `db.query.text` unless enabled; no span/measurement work without listeners (no allocation assertion — behavioural
check only).

## Section 5 — Cleanup, other libraries, docs

- `DbProviders`: registration race and `NotNullWhen` annotations fixed (C-M4); scope-factory open/closed docs fixed
  (C-M1).
- Two D1 deferred minors in code D2 rewrites are fixed: a failing rollback in the batch insert no longer replaces the
  original exception (the original is rethrown, the rollback failure traced); an `OperationCanceledException` from an interceptor is logged at `Debug`, not as an error.
- Version stays 10.1.0; BREAKING-CHANGES, MIGRATION, CHANGELOG get D2 entries after D1's.
- README: "Unit of Work and Transactions" rewritten (container-owned scope, joining, savepoints, `TransactionScope`),
  "Dependency Injection" rewritten around `AddXData`, new "Multiple databases" and "Telemetry" sections; every sample
  compiled in the container.
- Pending adjustments: AspNetCore.Net `DataUnitOfWorkBehavior` (nesting now composes; a failed `Result` is still
  committed); System.Events stores (constructor or registration changes found by building them); AotProbe (builder
  registration, joined transaction, telemetry).
- Throwaway Native AOT probe: `AddXData` over SQLite, a joined transaction, a savepoint, telemetry listeners.

## Breaking changes (to document)

1. `DataUnitOfWork` registered by DI borrows the container's scope; it no longer creates a second one.
2. `BeginTransaction(Async)` inside an active transaction joins it instead of throwing; an inner rollback makes the
   outer commit throw.
3. Default isolation level `Unspecified` instead of `ReadCommitted`.
4. `AddXDataCommandInterceptor<T>` adds to a chain instead of replacing; no default no-op interceptor registered.
5. `DataConnectionFactory.ConnectionString` comes from the `DbDataSource` (providers may normalise it).
6. A second commit/rollback of a `DataTransaction` throws.

## Review Focus (for the final reviewer)

1. One DI scope never opens two connections, whatever mix of unit of work, injected repositories and keyed services it
   resolves.
2. No combination of joined, savepoint and ambient transactions commits work that an inner participant rolled back.
3. A keyed database never receives another database's scope, SQL builder or interceptors.
4. A throwing interceptor or telemetry listener never changes a command's outcome.
5. No telemetry records command text or parameter values unless explicitly enabled.

## Out of scope (D3)

Generated entity metadata and mappers, reflection feature switch, per-reader materializer, structural selector cache,
`DataQueryArgsGenerator`, generated `CompiledDataQueryExtensions`, dialect architecture (including the O(n²) SQL text
and Oracle `''` as NULL), immutable `DataQueryBuilder`, `NullSemantics` enum, optimistic concurrency by `[Key]`; the other D1
deferred minors (nullable enum names, unknown-total caching, predicate-merge order, builder override bypass).
