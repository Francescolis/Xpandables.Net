# System.Data D4 — finalisation (design)

Date: 2026-09-30. Branch: `review/system-data-d4`. Owner decisions taken while brainstorming are marked **(owner)**.

## Goal

Close Xpandables.Data: no reflection left in the library, every item of
`docs/superpowers/backlog/2026-09-29-system-data-d3d.md` and the SQLite schema row of
`docs/superpowers/pending-adjustments.md` closed or explicitly ruled on, the usual green bar, one final review.
No `[Obsolete]` member exists in System.Data (checked) and none is added. One cycle, "D4" **(owner)**.

## Constraints

- Native AOT by source generation; no reflection fallback; no `UnconditionalSuppressMessage` in Xpandables.Data.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Oracle stays verified by SQL text only (no container), as decided on 2026-09-29.
- Tests run in the .NET SDK container; integration tests use Testcontainers (PostgreSQL, MySQL, SQL Server).
- Xpandables.Events is edited only where the SQLite change requires it (its test support and README).

## 1. No reflection in Xpandables.Data

### 1.1 SQL Server table-valued parameters: an app-supplied binder (owner)

- `DataSqlBuilderOptions.ConfigureTableValuedParameter` — `Action<DbParameter, string>?`, the parameter and the table
  type name. The application sets it once with the provider it references:
  `(parameter, typeName) => { var p = (SqlParameter)parameter; p.TypeName = typeName; p.SqlDbType = SqlDbType.Structured; }`.
- `SqlParameterBinder` calls it (after setting the value) instead of resolving `SqlDbType`/`TypeName` by name; the
  `StructuredAccessor` record, its cache, `MethodInvoker` and the `IL2070` suppression are removed.
- A set that resolves to a table type while no binder is set throws `NotSupportedException` naming
  `ConfigureTableValuedParameter` and `UseCollectionParameters = false` (chunked `IN` lists). The check runs when the SQL
  is built, so the error appears before any command runs.
- `BuildStructuredTable` keeps `DataTable`; the column type comes from a helper mapping the admitted element types to
  `typeof(...)` literals behind `[return: DynamicallyAccessedMembers(...)]` (the annotation `DataColumn` requires), so the
  `IL2067` suppression is removed and the trimmer verifies the flow.

### 1.2 Oracle: a placeholder is never reused (owner)

- `SqlDialectDefinition` gains `virtual bool BindsParametersByPosition => false`; `OracleDialect` returns `true`.
- `SqlWriter.Write(SqlFragment)` copies a fragment's text when it is written again (null-safe comparisons, `XOR`, …).
  When the dialect binds by position, the copy is re-emitted with fresh placeholders and duplicate parameters carrying
  the same value, so each placeholder occurs once and positional binding is correct.
- A compiled query's duplicate parameter records the parameter it copies, so the value bound to a slot at execution
  fills both.
- `SqlParameterBinder.BindByName`, its `PropertyInfo` cache and the `IL2075` suppression are removed.
- Other dialects' SQL is unchanged byte for byte (golden corpus).

### 1.3 Guard

A test scans the Xpandables.Data sources for `GetProperty(`, `GetMethod(`, `MethodInvoker`,
`UnconditionalSuppressMessage` and `[Obsolete`, and fails on any occurrence. Reading the members an expression tree
carries (`MemberExpression.Member`, a captured variable's `PropertyInfo.GetValue`) stays: the tree roots those members,
and it is not a lookup by name.

## 2. SQLite and table schemas (owner)

- `SqlDialectDefinition` gains `virtual string QualifyTable(string? schema, string table)`: quoted `schema.table`, or
  the quoted table without a schema. The builder's table-name cache calls it, so every statement kind follows.
- `SqliteDialect` writes the bare quoted table by default. `SqliteDialect.SchemaAsAttachedDatabase` (init, default
  `false`) keeps the schema as an attached database name: `new SqliteDialect { SchemaAsAttachedDatabase = true }`. The
  shared `SqlDialectDefinition.Sqlite` keeps the default.
- Other dialects unchanged; SQLite golden cases carrying a schema change deliberately (listed in the ledger).
- Xpandables.Events: its SQLite scripts already create bare tables; `System.Events.Tests/Support/SqliteEventsDatabase.cs`
  stops attaching an `Event` database, and the README drops the attach instruction.
- The pending row closes; BREAKING-CHANGES records that SQLite ignores the schema by default.

## 3. Backlog items

### Transactions
- M1: `BeginSavepoint(Async)` inside an ambient `TransactionScope` throws `NotSupportedException` ("a savepoint needs a
  local transaction") before anything is opened.
- M4: `HasActiveTransaction` is `true` while the connection is enlisted in an active ambient transaction.
- M5: `DataTransactionParticipant.Rollback` throws once its outer transaction completed; `Dispose` then does nothing.
- M6: a failing rollback inside a rollback-only commit keeps the "inner transaction rolled back" message and becomes its
  `InnerException`.
- M9: `SqlDialectDefinition.MaxSavepointNameLength` (virtual; SQL Server 32, PostgreSQL 63, MySQL 64, Oracle 128, SQLite
  and the base unlimited); a longer name throws `ArgumentException` before the command runs.

### Interceptors and telemetry
- M3: a flat `AddXDataCommandInterceptor<T>()` after `AddXData(...)` joins the existing chain and keeps its telemetry
  options (`RecordCommandText`) instead of replacing the chain factory.
- M7: a reader command's span, duration histogram and `CommandExecutedAsync` end when the reader closes; a failure while
  reading raises `CommandFailedAsync` and marks the span failed. Covers the read-back reader.
- M8: the duration histogram is recorded before the activity stops; both are guarded, so a throwing listener skips
  neither.

### Paging
- `GetPaginationAsync` issued after the page reader opened waits — outside the command gate, honouring its token — for
  the first row (whose `COUNT(*) OVER()` column holds the total) or the reader closing; an empty page still counts.

### Value objects and generation
- `DataValues`: a type is marked probed after its module constructor returns.
- A data value declared by `[assembly: DataValue(typeof(T))]` in a referenced assembly: the record generator adds
  `DataValues.Register<T, TPrimitive>` to the consuming assembly's `DataRecords` module initializer when a column uses it.
- Ordering operators check both operand types (`3 < o.Rank` via `op_LessThan(int, Rank)`).
- Oracle `''` split in sets unwraps the data value first.
- A set of data values resolves its SQL Server table type and PostgreSQL array by the primitive type.
- XDR006 is reported at the second property's location.

### Docs
- `IDataRepository`: `InsertAsync(TData)`, `InsertAsync<TIdentity>`, `UpdateAsync(TData)` document the generated columns
  read back into the entity.
- M12: `DataConnectionFactory.ConnectionString` may be normalised (Npgsql drops the password).
- M13: the D2 spec no longer says savepoints are gated on `SupportsSavepoints`.

## 4. Coverage, verification, closing

- Container tests (PostgreSQL, MySQL, SQL Server): the paged `COUNT(*) OVER()` total (also with a concurrent
  `GetPaginationAsync`), `EXISTS`, joins, compiled null slots; SQL Server table-valued parameters through the binder.
- AOT: a Native AOT publish of a small consumer (as in D3a) with 0 warnings, covering a compiled query with a
  reference-type slot, the table-valued parameter binder and the SQLite bare-table path. The repository's AotProbe
  project keeps its own pending rows.
- Green: Generators, Data, Data integration, Events, Events integration; 0 build warnings.
- One final whole-branch review on Opus (read-only); Critical and Important findings fixed test-first; Minor findings
  reported and fixed on the owner's request.
- BREAKING-CHANGES, MIGRATION, CHANGELOG; the D3d backlog marked done (only Oracle runtime verification remains, by the
  2026-09-29 decision); the SQLite row closed; memory updated; then the merge menu.

## Error handling summary

| Situation | Result |
|---|---|
| Table type resolved, no `ConfigureTableValuedParameter` | `NotSupportedException` at build time, naming the option and the `IN`-list fallback |
| Savepoint inside an ambient transaction | `NotSupportedException` before anything opens |
| Savepoint name longer than the dialect allows | `ArgumentException` before the command runs |
| Participant rolled back after its outer transaction completed | `InvalidOperationException`; `Dispose` does nothing |
| Rollback failing inside a rollback-only commit | `InvalidOperationException` ("inner transaction rolled back") with the failure as `InnerException` |

## Out of scope

- Oracle runtime verification (no container) — 2026-09-29 decision.
- The AotProbe, AspNetCore.Net and System.Rests rows of the pending adjustments — their own reviews.
