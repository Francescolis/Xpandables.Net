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

## Specifications

`DataSpecification` supports filtering, projection, joins, grouping, HAVING, ordering, paging, distinct queries, and custom table/view sources.

```csharp
using System.Data;

DataSpecification<Order, OrderSummary> specification = DataSpecification
    .For<Order>()
    .Where(order => order.CustomerId == customerId
        && order.IsDeleted == false)
    .OrderByDescending(order => order.CreatedAt)
    .Page(pageIndex, pageSize)
    .Select(order => new OrderSummary(order.Id, order.Total));

IAsyncEnumerable<OrderSummary> orders = repository.QueryAsync(specification);
```

Optional filters should be expressed in the predicate. Closure-only branches are simplified before SQL is emitted:

```csharp
Status? status = request.Status;

Expression<Func<Account, bool>> filter = account =>
    status == null || account.Status == status.Value;
```

Boolean expressions, nullable values, enum comparisons, string methods, collection `Contains`, conditional expressions, and SQL aggregate markers are translated when their expression shape is supported.

### Predicate Composition

Multiple `Where` calls combine with `AND`. `OrWhere` combines with `OR` and applies to the whole accumulated predicate, so `.Where(a).Where(b).OrWhere(c)` yields `(a AND b) OR c`. `WhereNot` negates its argument and combines with `AND`. Each has an overload taking a joined entity, so a join can be filtered on:

```csharp
DataSpecification<Order, Order> specification = DataSpecification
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

A set is expanded into an inline `IN` list, split into `OR`-ed batches at the dialect's limit (SQL Server 2000, Oracle 1000, SQLite 900, PostgreSQL and MySQL 10000). Batching bounds one `IN` list, not the command's total parameter count, so several large sets in one predicate can still exceed a provider ceiling.

Above `CollectionParameterThreshold` (200 by default), a set can instead be bound as a single parameter:

- **PostgreSQL** binds a native array and emits `col = ANY(@p0)`. This needs no schema changes, so the automatic path works out of the box.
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

Set `UseCollectionParameters = false` to disable the provider-binding path entirely.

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
    DataSpecification.For<Order>().Build());

long count = await repository.CountAsync(
    DataSpecification.For<Order>().Where(order => order.CustomerId == customerId).Build());

DataUpdater<Order> updater = DataUpdater.For<Order>()
    .SetProperty(order => order.Status, OrderStatus.Paid)
    .SetProperty(order => order.UpdatedAt, DateTime.UtcNow);

DataSpecification<Order, Order> target = DataSpecification.For<Order>()
    .Where(order => order.Id == orderId)
    .Build();

await repository.UpdateAsync(target, updater, cancellationToken);
await repository.DeleteAsync(target, cancellationToken);
```

The repository also supports `QueryFirstAsync`, `QueryFirstOrDefaultAsync`, `QuerySingleAsync`, `QuerySingleOrDefaultAsync`, `ExistsAsync`, raw SQL queries, batch inserts, and identity retrieval.

## Unit of Work and Transactions

```csharp
await using IDataConnectionScope scope = scopeFactory.CreateScope();
await using IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope);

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

| Method | Purpose |
|---|---|
| `AddXDataConnectionMsSqlServer`, `AddXDataConnectionPostgreSql`, `AddXDataConnectionMySql`, `AddXDataConnectionOracle`, `AddXDataConnectionSQLite` | Registers the database connection factory |
| `AddXDataConnectionScopeFactory` and `AddXDataConnectionScope` | Registers scoped command/transaction infrastructure |
| `AddXDataSqlServiceAccessorFor(SqlDialect)` | Registers the dialect SQL builder and `DataSqlMapper` |
| `AddXDataRepository<TEntity>` | Registers `IDataRepository<TEntity>` using `DataRepository<TEntity>` |
| `AddXDataRepository<TService, TImplementation>` | Registers a custom repository implementation |
| `AddXDataUnitOfWork` | Registers `IDataUnitOfWork` with command interception |
| `AddXDataCommandInterceptor<TInterceptor>` | Replaces the default command interceptor |

Use the keyed overloads when the application has more than one connection or data-access configuration.

## Main Types

- `DataRepository<TEntity>`
- `DataUnitOfWork`
- `DataConnectionScope`
- `DataTransaction`
- `DataSpecification`
- `DataUpdater<TEntity>`
- `IDataSqlBuilder` and the five dialect builders
- `DataSqlMapper`
- `SqlQueryResult` and `SqlParameter`
- `SqlFunctions`

## License

Apache License 2.0. See [LICENSE](../LICENSE).
