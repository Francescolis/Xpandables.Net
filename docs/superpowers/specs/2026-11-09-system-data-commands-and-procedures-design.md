# System.Data — stored procedures, output parameters and several result sets

Date: 2026-11-09 · Library: Xpandables.Data (10.1.1, not published) · Breaking changes allowed.

## Problem

`IDataRepository<TData>` cannot call a stored procedure, and its raw-SQL members lose data without saying so.

| # | Defect | Where |
|---|---|---|
| 1 | Every command is `CommandType.Text`: a procedure cannot be called by its name, only through dialect-specific text (`EXEC`, `CALL`, `BEGIN … END;`). | `PrepareRawCommand` |
| 2 | The pending savepoint statements are prefixed to the command text (`WithPending`): incompatible with `CommandType.StoredProcedure`, whose text is the name alone. | `DataConnectionScope.WithPending` |
| 3 | `SqlParameter.Direction` accepts `Output`, `InputOutput` and `ReturnValue`, but no member gives the values back: `ExecuteAsync` returns an `int` and disposes the command; `QueryRawAsync` is a lazy sequence, and ADO.NET fills the output parameters only once the reader is closed. | `ExecuteAsync`, `QueryRawAsync` |
| 4 | A raw read returns the first result set and drops the others: `ReadRowsAsync` never calls `NextResultAsync`. `QueryAsync(params IDataQuery[])` reads several result sets, but only one per generated query (`DataResults` is keyed by query instance). | `ReadRowsAsync`, `DataResults` |

Provider behaviour the design must absorb:

| Provider | Procedure call (`CommandType.StoredProcedure`) | Result sets | Output parameters |
|---|---|---|---|
| SQL Server (SqlClient) | RPC on the name | from the reader | after the reader is closed; `ReturnValue` declared as a parameter |
| MySQL (MySqlConnector) | `CALL name(…)`, built from the procedure's metadata (`information_schema`) | from the reader, then an empty status set (`FieldCount == 0`) | after the reader is closed |
| Oracle (ODP.NET) | `BEGIN name(…); END;` | implicit results (`DBMS_SQL.RETURN_RESULT`, 12c+) and `OUT SYS_REFCURSOR` parameters come out of the reader as result sets; a ref cursor parameter needs `OracleDbType.RefCursor` (no `DbType` for it) | after the reader is closed |
| PostgreSQL (Npgsql 7+) | `CALL name(…)` | a procedure returns no rows (only refcursors, read by `FETCH` in a transaction); a function `RETURNS TABLE`/`SETOF` is read with `SELECT * FROM fn(…)` | `INOUT`/`OUT` filled from the returned row |
| SQLite | none | several statements in one command → several result sets | none |

## Decision

One description type for a hand-written command — text or procedure — and two members that give back everything a
command produces: its output parameters, and every result set. The single-result members stay, as shortcuts that fail
loudly instead of losing data. Everything stays on `IDataRepository<TData>`, next to the raw-SQL members: the
interceptors, telemetry, transactions and deferred savepoints are reused as they are. A separate procedure executor was
rejected: it would need the execution core moved out of `DataRepository<TData>` for no gain to the caller.

Rule enforced by every member: **an output value or a result set is either given back to the caller, or the call
fails.** The one exception is explicit by name: `ExecuteAsync` runs `ExecuteNonQuery`, so rows a procedure returns are
not read (as in ADO.NET); `QueryMultipleAsync` reads them.

## Public API

### `DataCommand`

```csharp
public sealed class DataCommand
{
    public static DataCommand Text(string sql, params IEnumerable<SqlParameter> parameters);
    public static DataCommand Procedure(string name, params IEnumerable<SqlParameter> parameters);

    public string CommandText { get; }            // the SQL, or the procedure name as the database knows it
    public CommandType CommandType { get; }       // Text or StoredProcedure
    public IReadOnlyList<SqlParameter> Parameters { get; }
}
```

Checked at creation (`ArgumentException`):
- the text or name is not null, empty or white space;
- parameter names are unique (ordinal, ignoring case and a leading `@`, `:` or `?`): output values are read back by
  name;
- at most one `ReturnValue` parameter;
- an `Output` or `ReturnValue` parameter, or an `InputOutput` one whose value is `null`, has a `Type` (or a
  `Configure`): without it the provider guesses the type (SqlClient: `nvarchar`) and the value fails to convert.

### `SqlParameter.Configure`

```csharp
public Action<DbParameter>? Configure { get; init; }
```

Applied by `SqlParameterBinder` after everything else. It sets what a `DbType` cannot express, from the application,
which references its provider — no reflection, Native AOT safe:

```csharp
new SqlParameter
{
    Name = "orders",
    Direction = ParameterDirection.Output,
    Configure = p => ((OracleParameter)p).OracleDbType = OracleDbType.RefCursor,
}
```

### `DataCommandResult`

```csharp
public sealed class DataCommandResult
{
    public DataCommandResult(int rowsAffected, IReadOnlyDictionary<string, object?>? outputs = null); // test doubles
    public int RowsAffected { get; }                 // as the provider reports it; -1 when it does not (SET NOCOUNT ON)
    public T? GetOutput<T>(string name);             // Output, InputOutput or ReturnValue parameter; NULL → default
}
```

`GetOutput` matches names like `DataCommand` does and converts with `DataScalarConverter`; an unknown name, or the name
of an input parameter, throws `ArgumentException`. The constructor is public (owner decision, 2026-11-09): an application
returns one from a test double of `IDataRepository<T>`.

### `DataResultSets`

```csharp
public sealed class DataResultSets : IAsyncDisposable
{
    // Test doubles: the rows of each set (already of the type read; a mapper is not called), then the result.
    public static DataResultSets FromMemory(DataCommandResult result, params IEnumerable[] resultSets);
    public Task<IReadOnlyList<T>> ReadAsync<T>(CancellationToken cancellationToken = default);
    public Task<IReadOnlyList<T>> ReadAsync<T>(Func<DbDataReader, T> map, CancellationToken cancellationToken = default);
    public Task<DataCommandResult> CompleteAsync(CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}
```

- `ReadAsync` reads the next result set with columns, in order; result sets without columns (MySQL's status) are
  skipped. `ReadAsync<T>()` maps with the same row mapper as `QueryRawAsync<T>` (generated, AOT safe); the `map`
  overload gets the reader on each row and must not keep it.
- Reading past the last result set throws `InvalidOperationException` ("the command returned 2 result sets").
- `CompleteAsync` checks that no result set with columns is left (else `InvalidOperationException`: a result set would
  be lost), closes the reader and returns the output parameters and `RowsAffected` (`DbDataReader.RecordsAffected`).
- `DisposeAsync` without `CompleteAsync` (an exception path) closes the reader and checks nothing.
- The command is observed once: success at `CompleteAsync`/`DisposeAsync`, failure when a read throws.
- While it is open the connection is busy: another command on the same scope fails on providers without MARS.
- Calling a member after `CompleteAsync` or `DisposeAsync` throws `ObjectDisposedException`.

### `IDataRepository<TData>` — new members

```csharp
Task<DataCommandResult> ExecuteAsync(DataCommand command, CancellationToken cancellationToken = default);

Task<DataResultSets> QueryMultipleAsync(DataCommand command, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryRawAsync<TResult>(
    DataCommand command, Func<DbDataReader, TResult> mapper, CancellationToken cancellationToken = default);
```

`QueryMultipleAsync` opens the reader before it returns (the command runs when it is awaited, unlike the lazy
`QueryRawAsync`).

### `IDataRepository<TData>` — methods dedicated to stored procedures

```csharp
Task<DataCommandResult> ExecuteProcedureAsync(
    string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

Task<DataResultSets> QueryProcedureMultipleAsync(
    string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(
    string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);

IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(
    string name, Func<DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null,
    CancellationToken cancellationToken = default);
```

Each is its `DataCommand` counterpart with `DataCommand.Procedure(name, parameters)`, with the same rules. They are
interface members implemented by `DataRepository<TData>` (`public virtual`), not default interface members, which a
variable typed `DataRepository<T>` could not call.

```csharp
DataCommandResult result = await repository.ExecuteProcedureAsync("dbo.CloseOrder",
[
    new SqlParameter { Name = "id", Value = id },
    new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) },
]);
int total = result.GetOutput<int>("total");
```

### Changed members (breaking)

- `QueryRawAsync` (all overloads) reads one result set. After its last row, a following result set with columns
  throws `InvalidOperationException` pointing to `QueryMultipleAsync`; result sets without columns are skipped. A
  consumer that stops early stops the check too.
- `QueryRawAsync` and `ExecuteAsync(string, …)` refuse a parameter that is not `Input` when they are called
  (`ArgumentException` pointing to `ExecuteAsync(DataCommand)` and `QueryMultipleAsync`): its value could not be given
  back.
- The `string` overloads are shortcuts for `DataCommand.Text(sql, parameters)`; `ExecuteAsync(string, …)` keeps its
  `int` result.
- `DataCommandContext` gets `CommandType CommandType = CommandType.Text` as its last parameter.

## Behaviour

- **Command creation.** `PrepareRawCommand` takes a `DataCommand`. For a procedure it sets
  `CommandType.StoredProcedure` and the bare name, and does not call `WithPending`: the waiting savepoint statements
  are sent first by `DataConnectionScope.SendPendingAsync` (one extra round trip, only when one waits), awaited before
  the command executes (in `ReadRowsAsync`, `ExecuteAsync`, `QueryMultipleAsync`). A custom `IDataConnectionScope`
  sends them in `CreateCommand()` as today.
- **SQLite.** `DataCommand.Procedure` on a SQLite scope throws `NotSupportedException` when the member is called.
  Text commands with several statements work with `QueryMultipleAsync`.
- **Output values.** Read from the command's `DbParameter`s after the reader is closed (or after `ExecuteNonQuery`), by
  index: the binder adds one `DbParameter` per `SqlParameter`, in order. `DBNull` → `null`. Oracle `Guid` (`RAW(16)`)
  converts back as it does for columns.
- **Interceptors and telemetry.** The context carries the procedure name as `CommandText` and
  `CommandType.StoredProcedure`. The logging interceptor writes `StoredProcedure` before the name. Telemetry adds
  `db.stored_procedure.name` and names the span `{OperationType} {procedure}`. Each command, multiple or not, is one
  observation.
- **PostgreSQL.** `DataCommand.Procedure` calls a procedure (`CALL`) with `IN`/`INOUT` parameters, read with
  `ExecuteAsync`. Rows come from functions: `QueryRawAsync<T>(DataCommand.Text("SELECT * FROM fn(@a)", …))`,
  `DataQuerySource.Raw`, several functions in one round trip with `QueryAsync(q1, q2)` or `QueryMultipleAsync` over a
  text with several `SELECT`s. A procedure returning refcursors is not read automatically (documented).

## Documentation

- README, "Repository Operations": a "Stored procedures and several result sets" section — `DataCommand`,
  `ExecuteAsync(DataCommand)` with output and return value, `QueryMultipleAsync`, the provider table above (names and
  parameter binding per provider, MySQL metadata privileges, Oracle `BindByName` and ref cursors through `Configure`,
  PostgreSQL functions), the single-result rule of `QueryRawAsync`.
- README "Main Types": `DataCommand`, `DataCommandResult`, `DataResultSets`.
- XML documentation on every new and changed member; CHANGELOG (Xpandables.Data paragraph).

## Tests

Unit (`System.Data.Tests`, SQLite):
- `DataCommand` checks: empty text/name, duplicate names (prefix and case), two return values, output without type.
- `Procedure` on SQLite → `NotSupportedException`.
- `QueryRawAsync`/`ExecuteAsync(string)` with an output parameter → `ArgumentException`.
- `QueryRawAsync` over `SELECT 1; SELECT 2` → `InvalidOperationException` after the rows; early `break` → no exception;
  a trailing statement without columns → no exception.
- `QueryMultipleAsync` over two `SELECT`s: both read in order, a third read throws, `CompleteAsync` with an unread set
  throws, `DisposeAsync` without `CompleteAsync` does not, one interceptor observation (success and failure paths).
- `ExecuteAsync(DataCommand.Text)` returns the rows affected.
- `Configure` runs after the binder's own settings.
- `ForwardingRepository` (CompiledDataUpdateTests) forwards the new members.

Integration (`System.Data.IntegrationTests`, Testcontainers):
- SQL Server: procedure with input, output, return value and two result sets; `SET NOCOUNT ON` → `RowsAffected` −1; a
  procedure inside a deferred savepoint, rolled back with it.
- MySQL: procedure with an `OUT` parameter and two result sets (status set skipped).
- Oracle: implicit results (two sets); `OUT SYS_REFCURSOR` through `Configure`; an anonymous block
  (`DataCommand.Text("BEGIN … :total … END;")`) with an output bind.
- PostgreSQL: procedure with an `INOUT` parameter through `ExecuteAsync`; a `RETURNS TABLE` function through
  `QueryRawAsync`; `QueryMultipleAsync` over two `SELECT`s.
- Every provider: `QueryRawAsync` over a two-set command throws.

AOT probe: one `QueryMultipleAsync` and one `ExecuteAsync(DataCommand)` call, published and run clean.

## To verify during implementation

- Npgsql: names of `CommandType.StoredProcedure` parameters (named vs positional arguments) and `OUT` parameters of a
  procedure (PostgreSQL 14+).
- ODP.NET: implicit results and ref cursor parameters surfaced by `NextResult` with `ExecuteReader`; binding by name
  for procedures.
- MySqlConnector: the procedure metadata read needs `SELECT` on `mysql.proc`/`information_schema.routines`.
