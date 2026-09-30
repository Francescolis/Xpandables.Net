# System.Data (Xpandables.Data) — deferred follow-ups (D3d backlog)

The System.Data review ended with D3c (merged 2026-09-29). The owner set Oracle runtime support aside and chose to
record the remaining infrastructure minors here instead of running a D3d cycle. Each item names the decision already
taken, where one was, so a later cycle starts from it. Sources: the ledgers under `.superpowers/sdd/2026-09-28-system-data-*`
and `.superpowers/sdd/2026-09-29-system-data-d3c-values-and-generated-columns/progress.md`.

## D4 (2026-09-30): done

Every item below was closed by the System.Data D4 finalisation (spec
`docs/superpowers/specs/2026-09-30-system-data-d4-finalisation-design.md`), with the SQLite schema pending row and the
reflection left in `SqlParameterBinder`. The Oracle runtime is verified too: the owner asked for an Oracle container
(Testcontainers, `gvenzl/oracle-free:23-slim-faststart`) and the dialect suite passes on it without `BindByName`
(positional binding, `RETURNING … INTO`, `NUMBER(1)` → `bool`, `RAW(16)` → `Guid`, identity batches).

## Decisions already taken (2026-09-29 brainstorming)

- Oracle: no container for now. Oracle stays verified by SQL text only; ODP.NET output-parameter types
  (`OracleDecimal`, `OracleString`, `OracleBinary`), the D3c output sizes (`string` 32767, `byte[]` 2000), `NUMBER(1)` →
  `bool`, `RAW(16)` → `Guid` and identity values read back as `decimal` remain unverified at run time.
- M1: a savepoint requested inside an ambient `TransactionScope` throws `NotSupportedException` ("a savepoint needs a
  local transaction"), checked before anything is opened.
- M7: a reader command's span, duration histogram and the interceptor's `CommandExecutedAsync` end when the reader
  closes; a failure while reading raises `CommandFailedAsync` and marks the span failed (covers the D3c read-back reader
  too).
- A data value declared by `[assembly: DataValue(typeof(T))]` in a referenced assembly is re-registered by the consumer:
  the record generator adds `DataValues.Register<T, TPrimitive>` to the consuming assembly's `DataRecords` module
  initializer when a column uses it.

## Paging

- The paged total can be cached as "unknown": a concurrent `GetPaginationAsync` between the page reader opening and its
  first row gets a null total, and AsyncPaged caches it for the enumerable's lifetime. Fix on the Data side: wait
  (outside the command gate, honouring the token) for the first row or the reader closing.

## Transactions (D2)

- M1 — see the decision above.
- M4 — `HasActiveTransaction` is false inside an ambient transaction the connection is enlisted in.
- M5 — a participant can be rolled back after its outer transaction completed; `Rollback` should throw and `Dispose`
  should do nothing (as `DataSavepoint` already does).
- M6 — a failing rollback inside a rollback-only commit replaces the "inner transaction rolled back" message; keep the
  message and put the rollback failure in `InnerException`.
- M9 — savepoint names are not length-checked per dialect (SQL Server 32, PostgreSQL 63, MySQL 64, Oracle 128).
- M12 — docs: `DataConnectionFactory.ConnectionString` may be normalised (Npgsql drops the password).
- M13 — docs: the D2 spec still says savepoints are gated on `SupportsSavepoints`.

## Interceptors and telemetry (D2)

- M3 — a flat `AddXDataCommandInterceptor<T>()` after `AddXData(...)` replaces the chain factory and loses the builder's
  telemetry options (`RecordCommandText`).
- M7 — see the decision above.
- M8 — a telemetry listener throwing on activity stop skips the duration histogram; record it first, guard both.

## Value objects and generation (D3c)

- `DataValues` probe race: a thread failing `_probed.TryAdd` while another runs `RunModuleConstructor` answers "not
  registered" for that call; mark the probe after the call returns.
- Cross-assembly `[assembly: DataValue]` registration — see the decision above.
- The ordering-operator check tests only `binary.Left.Type`; a mixed operator (`3 < o.Rank` via `op_LessThan(int, Rank)`)
  is translated.
- Oracle `''` split in sets tests the wrapper before unwrapping: a data value holding `""` is not moved to `IS NULL`.
- SQL Server table-type (and PostgreSQL array) lookup for a set of data values resolves by the value type, not the
  primitive.
- `IDataRepository` XML docs for `InsertAsync(TData)`, `InsertAsync<TIdentity>` and `UpdateAsync(TData)` do not mention
  the generated columns read back into the entity.
- XDR006 is reported at the record's location, not the second property's.

## Coverage (D1)

- No container coverage for the paged `COUNT(*) OVER()` total, `EXISTS`, joins and compiled null slots; the AOT probe
  has no reference-type slot.
