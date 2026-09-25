# System.Data

`Xpandables.Data` is a provider-aware ADO.NET data access package for .NET 10.

## Installation

```bash
dotnet add package Xpandables.Data
```

Install the ADO.NET provider used by the application:

```bash
dotnet add package Microsoft.Data.SqlClient
dotnet add package Npgsql
dotnet add package MySqlConnector
dotnet add package Oracle.ManagedDataAccess.Client
dotnet add package Microsoft.Data.Sqlite
```

## Supported Providers

| Dialect | Builder | Identifier quoting | Pagination |
|---|---|---|---|
| SQL Server | `MsDataSqlBuilder` | `[Name]` | `OFFSET/FETCH`, `TOP` |
| PostgreSQL | `PostgreDataSqlBuilder` | `"Name"` | `LIMIT/OFFSET` |
| MySQL | `MyDataSqlBuilder` | `` `Name` `` | `LIMIT/OFFSET` |
| Oracle | `OracleDataSqlBuilder` | `"Name"` | `OFFSET/FETCH` |
| SQLite | `LiteDataSqlBuilder` | `"Name"` | `LIMIT/OFFSET` |

## Queries

`DataQuery` supports filtering, projection, joins, grouping, HAVING, ordering, paging, distinct queries, and custom sources — a view, a table-valued function, a derived table or another query.

```csharp
using System.Data;

DataQuery<Order, OrderSummary> query = DataQuery
    .For<Order>()
    .Where(order => order.CustomerId == customerId
        && order.IsDeleted == false)
    .OrderByDescending(order => order.CreatedAt)
    .Page(pageIndex, pageSize)
    .Select(order => new OrderSummary(order.Id, order.Total));

IAsyncEnumerable<OrderSummary> orders = repository.QueryAsync(query);
```

Optional filters should be expressed in the predicate. Closure-only branches are simplified before SQL is emitted:

```csharp
Status? status = request.Status;

Expression<Func<Account, bool>> filter = account =>
    status == null || account.Status == status.Value;
```

Boolean expressions, nullable values, enum comparisons, string methods, collection `Contains`, conditional expressions, and SQL aggregate markers are translated when their expression shape is supported.

### Sources

`For<T>()` reads the entity's table (from `[Table]` or the type name). `For<T>(DataQuerySource)` reads from something else, and the source says what it is — the builder never inspects text to decide:

```csharp
DataQuerySource.Table("vw_ActiveProducts", schema: "reporting")          // quoted by the dialect
DataQuerySource.Raw($"dbo.GetOrders({customerId}, {since})")              // as written; values → @p0, @p1
DataQuerySource.Raw($"[dbo].[Products] WITH (NOLOCK)")                    // as written, no values
DataQuerySource.Subquery($"SELECT * FROM Products WHERE Region = {region}") // parenthesised; values → parameters
DataQuerySource.Subquery(activeProducts)                                   // another IDataQuery, translated with the same builder
```

Interpolated values in `Raw` and `Subquery` are always parameters; the text of the string is yours and is dialect-specific by nature (Oracle wants `TABLE(fn())`, for instance). `Subquery(IDataQuery)` merges the inner query's parameters — compiled-query slots included — with the outer statement's. A query with a source can be read and counted but not updated or deleted. The columns a source exposes must match the entity's properties.

### Predicate Composition

Multiple `Where` calls combine with `AND`. `OrWhere` combines with `OR` and applies to the whole accumulated predicate, so `.Where(a).Where(b).OrWhere(c)` yields `(a AND b) OR c`. `WhereNot` negates its argument and combines with `AND`. Each has an overload taking a joined entity, so a join can be filtered on:

```csharp
DataQuery<Order, Order> query = DataQuery
    .For<Order>()
    .InnerJoin<Customer>((order, customer) => order.CustomerId == customer.Id)
    .Where<Customer>((order, customer) => customer.Region == "EU")
    .OrWhere(order => order.Total > 10_000m)
    .Build();
```

### Supported Predicate Shapes

| Category | Examples |
| --- | --- |
| Comparison | `==`, `!=`, `<`, `<=`, `>`, `>=`, `??` |
| Logical | `&&`, `\|\|`, `!`, and the non-short-circuit `&`, `\|`, `^` over booleans |
| Boolean | bare members, `bool?` via `.Value` / `.GetValueOrDefault()` / a cast, `== true`, `!= false` |
| Bitwise | `&`, `\|`, `^` over integers and `[Flags]` enums, e.g. `(e.Permissions & Read) == Read` |
| Arithmetic | `+`, `-`, `*`, `/`, `%`, unary `-` |
| Null | `== null`, `!= null`, `.HasValue`, `!.HasValue` |
| String | `Contains`, `StartsWith`, `EndsWith`, `Equals`, `ToLower`, `ToUpper`, `Trim`, `TrimStart`, `TrimEnd`, `Substring`, `Replace`, `IndexOf`, `Concat`, `Length`, `IsNullOrEmpty`, `IsNullOrWhiteSpace` |
| Date | `.Year`, `.Month`, `.Day`, `.Hour`, `.Minute`, `.Second`, `.Millisecond`, `.DayOfYear`, `.DayOfWeek`, `.Date`, `AddYears`/`AddMonths`/`AddDays`/`AddHours`/`AddMinutes`/`AddSeconds`/`AddMilliseconds` |
| Math | `Abs`, `Ceiling`, `Floor`, `Round`, `Sqrt`, `Pow`, `Exp`, `Log`, `Log10`, `Sign` |
| Set | `collection.Contains(e.Id)`, `SqlFunctions.In` |
| Markers | `SqlFunctions.Like`, `NotLike`, `Between`, `In`, `InTable`, `InArray`, `Exists` |

String and date functions are emitted per dialect. Two differences are inherent rather than papered over: T-SQL's `LEN` ignores trailing spaces while `LENGTH`/`CHAR_LENGTH` do not, and SQLite date translation relies on dates being stored as ISO-8601 text, which is how this library maps them.

### Null Semantics

By default `a != b` emits `(a <> b)`, which SQL's three-valued logic evaluates to `NULL` — and so excludes — when either side is `NULL`. `Where(p => p.Category != "x")` therefore drops rows whose `Category` is `NULL`, unlike the equivalent in-memory query. Enable Entity Framework Core's behaviour with:

```csharp
services.AddXDataSqlBuilderOptions(options => options.UseRelationalNullSemantics = true);
```

Comparisons involving a nullable column are then expanded to be null-aware. Column nullability comes from nullable reference type annotations and `[Required]`; an entity assembly compiled without NRT reports every reference-typed column as nullable, which over-expands the predicate but never returns wrong rows. The expansion applies to `WHERE`, `HAVING` and `JOIN ... ON` alike, so enabling it can change join cardinality.

### Large `IN` Sets

On PostgreSQL a set is always one array parameter, `col = ANY(@p0)`, whatever its size: the statement's text does not depend on the number of values, and a compiled query can take the set as an argument (`args.Ids.Contains(e.Id)`).

On the other dialects a set is expanded into an inline `IN` list, split into `OR`-ed batches at the dialect's limit (SQL Server 2000, Oracle 1000, SQLite 900, MySQL 10000). Batching bounds one `IN` list, not the command's total parameter count, so several large sets in one predicate can still exceed a provider ceiling.

Above `CollectionParameterThreshold` (200 by default), a set can instead be bound as a single parameter:
- **SQL Server** binds a table-valued parameter and emits `col IN (SELECT * FROM @p0)`. This requires a user-defined table type that already exists in the database, bound to one column type — so it is opt-in, either per call site with `SqlFunctions.InTable` or per element type:

  ```sql
  CREATE TYPE dbo.IntList AS TABLE (Value int NOT NULL PRIMARY KEY);
  GRANT EXECUTE ON TYPE::dbo.IntList TO [app_user];  -- required, and routinely forgotten
  ```

  ```csharp
  services.AddXDataSqlBuilderOptions(options =>
      options.TableTypeNames[typeof(int)] = "dbo.IntList");
  ```

  Without a registered type the set degrades to chunked `IN` lists rather than emitting SQL that would fail at execution.
- **MySQL, Oracle and SQLite** have no equivalent. They always use chunked `IN` lists, and throw `NotSupportedException` only for an explicit `SqlFunctions.InTable` or `InArray` call.

Set `UseCollectionParameters = false` to disable the provider-binding path entirely. Neither option applies to PostgreSQL.

### Compiled Queries

Translating a query to SQL costs a few microseconds per call. A client-side selector is compiled once per structure — a query rebuilt per call with new captured values reuses it — and its SQL reads only the columns it uses. On a hot path, compile the query once and bind its arguments at execution time:

```csharp
public sealed record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize) : IDataQueryArgs;

private static readonly CompiledDataQuery<Product, ProductFilter, ProductDto> ActiveAbove =
    DataQuery.Compile<Product, ProductFilter, ProductDto>(args =>
        DataQuery.For<Product>()
            .Where(p => p.IsActive && p.Price > args.MinPrice && p.CategoryId == args.CategoryId)
            .OrderBy(p => p.Name)
            .Page(args.PageIndex, args.PageSize)
            .Select(p => new ProductDto(p.Id, p.Name, p.Price)));

await foreach (ProductDto dto in repository.QueryAsync(ActiveAbove, new ProductFilter(100m, categoryId, pageIndex, 20), cancellationToken))
{
    // ...
}
```

The factory runs once. Inside it, a read of a property of the argument type is emitted as a SQL parameter placeholder; everything else — captured locals, `DateTime.UtcNow`, literal paging — is evaluated at that moment and stays fixed. The argument type is yours — a `partial` type marked `[DataQueryArgs]`, a positional `record` being the natural fit — and the `Xpandables.Generators` package emits everything the machinery needs: the `IDataQueryArgs` implementation, `ReadSlots()`, and a registration of the slot order with a placeholder factory that calls the real constructor. Nothing about the type is discovered at run time, so there is no reflection to trim and no behaviour that differs under Native AOT. A type written without the generator is registered by hand with `DataQueryArgs.Register<T>(placeholder, slotNames)`; an unregistered type is rejected by `Compile`. For a one-off, the ready-made `DataQueryArgs<T1, …, T8>` holders expose `Value` / `Value1`…`Value8` instead:

```csharp
DataQuery.Compile<Product, decimal, ProductDto>(args =>
    DataQuery.For<Product>().Where(p => p.Price > args.Value).Select(p => new ProductDto(p.Id, p.Name, p.Price)));
``` The SQL is produced the first time the query meets a `IDataSqlBuilder` — the SELECT and the COUNT from one translation — and reused for that builder's lifetime; `Prepare(builder)` produces it eagerly so an unsupported construct fails at start-up. An UPDATE whose updater sets constant values is translated once per set of updated properties.

`Bind(...)` returns an `IBoundDataQuery<TData, TResult>` accepted by every repository method, so `QuerySingleAsync`, `QueryPagedAsync`, `DeleteAsync` and `UpdateAsync` work too. The extension methods `QueryAsync`, `QueryFirstOrDefaultAsync`, `QuerySingleOrDefaultAsync` and `CountAsync` take the compiled query and its arguments directly.

A slot can stand wherever a scalar constant can: comparisons, arithmetic, `Contains`/`StartsWith`/`EndsWith` patterns (wildcards are escaped at bind time), enums against text columns. An `int` slot can also be passed to `Skip`, `Take`, `Top` and `Page`, which then emit `OFFSET @p ROWS` / `LIMIT @p` / `TOP (@p)` instead of a literal; `Page(args.PageIndex, args.PageSize)` binds the offset as `index * size`, so both values must be arguments (or both literals). It cannot supply the set of an `IN` clause except on PostgreSQL, where the set is one array parameter — elsewhere the SQL text depends on the number of values — and a `null` argumentis sent as `NULL`, which `=` never matches. An unbound placeholder that reaches a command throws rather than running with a missing value.

Outside an expression an `int` slot evaluates to a reserved negative marker (`DataQueryArgs.PagingMarker`), which is how `Skip(args.Value)` is recognised; `compiled.Template.Skip` shows that marker, while a bound query reports the real value.

#### What the generator emits

For a `[DataQueryArgs] partial` type, the generator adds the `IDataQueryArgs<TSelf>` implementation: a `ReadSlots()` listing the public properties in declaration order (kept if you wrote one), a static `CreatePlaceholder()` that runs the real constructor and puts the paging marker in every `int` slot, the static `SlotNames`, and a module initializer calling `DataQueryArgs.Register<T>()`. A type written by hand can implement `IDataQueryArgs<TSelf>` itself and call `DataQueryArgs.Register<T>()`, or keep calling `Register<T>(placeholder, slotNames)`. The generator reports an error at build time when the type is not `partial` (XDQ001), is generic or abstract (XDQ002), has an `int` property that is neither a constructor parameter nor settable (XDQ003) — the one case where `Skip(args.X)` could silently read `0` — or has more than 64 public properties (XDQ004). `Compile` still checks, once, that `ReadSlots()` and the registration agree on the slot order.

Measured with BenchmarkDotNet (`System.Data.Benchmarks`, .NET 10, SQL Server dialect, 3-term predicate with ordering and paging):

| Operation | Per call | Allocated |
|---|---:|---:|
| `BuildSelect` on a pre-built `DataQuery` | 2.5 µs | 6.2 KB |
| `Bind(4 args, paging included)` + `BuildSelect` on a compiled query | 96 ns | 528 B |
| `Bind(ProductFilter record)` + `BuildSelect` on a compiled query | 99 ns | 576 B |
| `Bind([DataQueryArgs] generated record)` + `BuildSelect` on a compiled query | 104 ns | 576 B |
| Map 100 rows, client-side selector, query rebuilt per call | 203 µs | 39.9 KB |
| Map 100 rows, client-side selector, compiled or static query | 22 µs | 31.3 KB |

The second pair also applies to a plain `DataQuery` kept in a `static readonly` field: the mapper shares the compiled selector across readers as long as the same expression instance is reused.

Reading the arguments of a 12-property record at `Bind` (`ArgsReadBenchmarks`) costs about 40 ns whether `ReadSlots()` is generated or hand-written; the 400 B allocated are the array and the boxed values, which `DbParameter.Value` needs anyway. An earlier reflection-based reader measured 108 ns for the same record and was removed, along with its Native AOT hazards.

## Table and Column Metadata

`TableAttribute` supplies the table and schema. `ColumnAttribute.Name` supplies the column name. `ColumnAttribute.TypeName` supplies the target SQL storage type when parameter conversion depends on it.

For example, an enum stored as a text column containing its numeric value can be mapped as:

```csharp
[Table("Accounts", Schema = "Registration")]
public sealed class Account
{
    [Column("Status", TypeName = "varchar(50)")]
    public AccountStatus Status { get; set; }
}
```

The SQL builder uses this metadata consistently for predicates, joins, inserts, updates, and `Contains` values.

## Repository Operations

```csharp
IAsyncEnumerable<Order> query = repository.QueryAsync(
    DataQuery.For<Order>().Build());

long count = await repository.CountAsync(
    DataQuery.For<Order>().Where(order => order.CustomerId == customerId).Build());

DataUpdater<Order> updater = DataUpdater.For<Order>()
    .SetProperty(order => order.Status, OrderStatus.Paid)
    .SetProperty(order => order.UpdatedAt, DateTime.UtcNow);

DataQuery<Order, Order> target = DataQuery.For<Order>()
    .Where(order => order.Id == orderId)
    .Build();

await repository.UpdateAsync(target, updater, cancellationToken);
await repository.DeleteAsync(target, cancellationToken);
```

The repository also supports `QueryFirstAsync`, `QueryFirstOrDefaultAsync`, `QuerySingleAsync`, `QuerySingleOrDefaultAsync`, `ExistsAsync`, raw SQL queries, batch inserts, and identity retrieval.

- **Batch inserts** (`InsertAsync(IEnumerable<T>)`) are split so that no statement exceeds the provider's
  parameter limit (2 100 for SQL Server, 32 766 for SQLite, 65 535 for PostgreSQL, MySQL and Oracle); several
  statements run in the caller's transaction, or in one of their own. Oracle batches use `INSERT ALL`.
- **Identity retrieval** (`InsertAsync<TIdentity>`) converts the provider's value (a `long` from SQLite, a
  `decimal` from Oracle) to `TIdentity`. It uses `RETURNING` on PostgreSQL and SQLite, `OUTPUT INSERTED` on SQL
  Server, `LAST_INSERT_ID()` on MySQL/MariaDB and an output parameter (`RETURNING … INTO`) on Oracle.
- **Parameters**: a `NULL` is sent with the type of its column (a null `byte[]` as binary); a wrapped identifier
  (a type with an implicit conversion to `Guid`, `int`…) is sent as its scalar and read back through its
  conversion from it. On PostgreSQL a `DateTime` is left for Npgsql to type from its `Kind` (`timestamp` or
  `timestamptz`).

## Connections

A connection scope (`IDataConnectionScope`) is the database access of one unit of work. Created over a
`DbDataSource` — the provider's pool — it holds no connection between commands: each command leases one
(`LeaseAsync`) and gives it back when it completes, and a query keeps its lease until its reader is disposed. A
request therefore occupies a pool slot only while a command runs, and independent commands of one scope may run
concurrently.

The scope pins one connection, lent to every command:

- while a transaction is active — inside one, commands run one at a time, and a command started while another
  command or an open reader holds the connection throws `InvalidOperationException`;
- once `Connection`, `CreateCommand()` or `EnsureOpenAsync` is used, for code that needs session state (`SET`
  options, temporary tables) across commands;
- when created with `pinConnection: true` (`new DataConnectionScopeFactory(factory, pinConnection: true)`);
- for a private SQLite in-memory database, which exists only in its connection.

A paged query counts its total on a lease of its own; on a pinned connection it counts first, in one `DbBatch`
with the rows when the provider supports batching.

Npgsql resets a connection returned to its pool (`DISCARD ALL`, sent with the next command); with a lease per
command, that reset is paid per command. On a saturated pool serving requests that do nothing but database work,
it costs more than it did when a request held its connection throughout (41 ms instead of 24 ms for 64 requests
of two commands on 8 connections). Add `No Reset On Close=true` to the connection string to avoid it: the library
leaves session state on a connection only when a scope is pinned, and code that sets it there should clear it
before the scope ends.

## Unit of Work and Transactions

```csharp
await using IDataConnectionScope scope = scopeFactory.CreateScope();
await using IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope, sqlServiceAccessor);

await unitOfWork.BeginTransactionAsync(cancellationToken);
try
{
    IDataRepository<Order> orders = unitOfWork.GetRepository<Order>();
    await orders.InsertAsync(order, cancellationToken);
    await unitOfWork.CurrentTransaction!.CommitAsync(cancellationToken);
}
catch
{
    await unitOfWork.CurrentTransaction?.RollbackAsync(cancellationToken);
    throw;
}
```

## Dependency Injection

The package provides registrations for SQL builders, connection factories, connection scopes, repositories, units of work, SQL mappers, and command interceptors through `Microsoft.Extensions.DependencyInjection`.

PostgreSQL example:

```csharp
using Microsoft.Extensions.DependencyInjection;
using System.Data;

services.AddXDataConnectionPostgreSql(connectionString);
services.AddXDataConnectionScopeFactory();
services.AddXDataConnectionScope();
services.AddXDataSqlServiceAccessorFor(SqlDialect.PostgreSql);
services.AddXDataUnitOfWork();
services.AddXDataRepository<Order>();
```

The minimum registrations are a connection factory, connection scope factory/scope, SQL service accessor, and repository. `AddXDataUnitOfWork` is required only when the application resolves `IDataUnitOfWork`.

One connection scope serves a container scope (a request): the unit of work registered by `AddXDataUnitOfWork`
runs on it, and so do the repositories injected in the request, so a transaction begun on the unit of work covers
their commands. Repositories are Scoped by default; a singleton registration is rejected.

A named database is registered over a `DbDataSource` the application registers under the same key, so the
library takes no provider dependency:

```csharp
services.AddNpgsqlDataSource(connectionString, serviceKey: "main");
services.AddXDataSource("main", SqlDialect.PostgreSql);
services.AddXDataRepository<Order>("main");

// Resolved with [FromKeyedServices("main")]: IDataConnectionScope, IDataUnitOfWork, IDataRepository<Order>.
```

Registrations follow one rule: a method that makes a choice (a dialect, a type) replaces the previous choice —
the last one wins, for the connection factory as for the SQL builder — and a method that adds a default keeps
what is already registered. Calling a method twice never registers a service twice. A repository whose
connection scope and SQL builder are of different dialects is rejected when it is constructed. A connection
string read from configuration must name its provider (`Provider=Npgsql`); none is assumed.

A repository registered with a scope factory (`AddXDataRepository<TService, TImplementation>(factory)`) gets a
scope that is released with the container scope that resolved it. Keyed registrations are registered under
their key.

| Method | Purpose |
|---|---|
| `AddXDataConnectionMsSqlServer`, `AddXDataConnectionPostgreSql`, `AddXDataConnectionMySql`, `AddXDataConnectionOracle`, `AddXDataConnectionSQLite` | Registers the database connection factory |
| `AddXDataConnectionScopeFactory` and `AddXDataConnectionScope` | Registers scoped command/transaction infrastructure |
| `AddXDataSqlServiceAccessorFor(SqlDialect)` | Registers the dialect SQL builder and `DataSqlMapper` |
| `AddXDataRepository<TEntity>` | Registers `IDataRepository<TEntity>` using `DataRepository<TEntity>` |
| `AddXDataRepositoryKeyed<…>(key, …)` | The same, under a service key |
| `AddXDataRepository<TService, TImplementation>` | Registers a custom repository implementation |
| `AddXDataUnitOfWork` | Registers `IDataUnitOfWork`, on the request's connection scope, with command interception |
| `AddXDataSource(name, dialect)` | Registers a named database over the application's keyed `DbDataSource`: its scope, SQL services and unit of work |
| `AddXDataRepository<TEntity>(name)` | Registers a scoped repository on a named database |
| `AddXDataCommandInterceptor<TInterceptor>` | Replaces the default command interceptor |

The default interceptor logs each command before it runs at `Debug`, after it succeeds at
`DataCommandInterceptorOptions.ExecutedLogLevel` (`Debug` by default), as a warning past `SlowCommandThreshold`,
and as an error when it fails.

Use the keyed overloads when the application has more than one connection or data-access configuration.

## Main Types

- `DataRepository<TEntity>`
- `DataUnitOfWork`
- `DataConnectionScope` and `DataConnectionLease`
- `DataTransaction`
- `DataQuery`, `DataQuerySource`, `CompiledDataQuery<...>` and `DataQueryArgs<...>`
- `DataUpdater<TEntity>`
- `IDataSqlBuilder` and the five dialect builders
- `DataSqlMapper`
- `SqlQueryResult` and `SqlParameter`
- `SqlFunctions`

## License

Apache License 2.0. See [LICENSE](../LICENSE).
