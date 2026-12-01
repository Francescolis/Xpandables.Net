# Xpandables.Data (System.Data) — API cheat sheet for a Native AOT minimal API on PostgreSQL (Npgsql 10)

Source: `System.Data/` (assembly/package `Xpandables.Data`, root namespace `System.Data`), its README,
`System.Data.Tests`, `System.Data.IntegrationTests` (Testcontainers `postgres:16-alpine`), `AotProbe/Program.cs`.

Namespaces you need:
```csharp
using System.Data;                                   // DataQuery, IDataRepository<T>, IDataUnitOfWork, DbProviders, SqlDialect, [DataRecord]...
using System.Data.Common;                            // DbCommand, DbProviderFactories
using System.ComponentModel.DataAnnotations;         // [Key], [ConcurrencyCheck], [Required], [Timestamp]
using System.ComponentModel.DataAnnotations.Schema;  // [Table], [Column], [NotMapped], [DatabaseGenerated]
using Microsoft.Extensions.DependencyInjection;      // AddXData, DataBuilder (DataBuilder lives in this namespace)
using Npgsql;                                        // NpgsqlFactory, NpgsqlDataSource, PostgresException, PostgresErrorCodes
// IAsyncPagedEnumerable<T> / Pagination: namespace System.Collections.Generic (package Xpandables.AsyncPaged, a dependency)
```
Packages: `Xpandables.Data` (brings `Xpandables.Generators` as an analyzer: nothing else to install) + `Npgsql`.

---------------------------------------------------------------------------------------------------------------------

## 1. DI registration

### 1a. Provider registration (required before any `UsePostgreSql` / `DataConnectionFactory(name, cs)`)
```csharp
DbProviderFactories.RegisterFactory("Npgsql", NpgsqlFactory.Instance);              // README
// or, idempotent + thread-safe (what the integration fixture and AotProbe use):
DbProviders.RegisterIfNotExists(DbProviders.PostgreSql.InvariantName, NpgsqlFactory.Instance);
```
`System.Data.DbProviders` (static):
```csharp
public static class PostgreSql { public const string InvariantName = "Npgsql"; public const string DisplayName = "PostgreSQL"; }
public static bool TryGetDialect(string? providerInvariantName, out SqlDialect dialect)
public static SqlDialect GetDialect(string providerInvariantName)            // ArgumentException when unknown
public static DbProviderFactory GetFactory(string providerInvariantName)     // ArgumentException when not registered
public static bool TryGetFactory(string providerInvariantName, [NotNullWhen(true)] out DbProviderFactory? factory)
public static bool IsRegistered(string providerInvariantName)
public static bool RegisterIfNotExists(string providerInvariantName, DbProviderFactory factory)
```
Unregistered provider -> `ArgumentException` ("Database provider 'Npgsql' is not registered...") when the
connection factory is built (i.e. at first resolve, not at `AddXData`).

### 1b. `AddXData` — the one-call registration (namespace `Microsoft.Extensions.DependencyInjection`)
```csharp
public static IServiceCollection AddXData(this IServiceCollection services, Action<DataBuilder> configure)
public static IServiceCollection AddXData(this IServiceCollection services, string key, Action<DataBuilder> configure) // keyed DB
```
`public sealed class DataBuilder` — exactly ONE `Use…` call (zero or two -> `InvalidOperationException`):
```csharp
public DataBuilder UseDataSource(DbDataSource dataSource, SqlDialect dialect)        // you own/dispose the data source
public DataBuilder UsePostgreSql(string connectionString)                           // needs "Npgsql" registered (1a)
public DataBuilder UseConnectionStringName(string name)                             // IConfiguration ConnectionStrings:{name}, must contain "Provider=Npgsql"
public DataBuilder UseSqlDialect(SqlDialectDefinition definition)                   // e.g. a PostgreSqlDialect subclass; Dialect must match
public DataBuilder ConfigureSqlBuilder(Action<DataSqlBuilderOptions> configure)     // e.g. NullSemantics
public DataBuilder ConfigureTelemetry(Action<DataTelemetryOptions> configure)       // RecordCommandText
public DataBuilder AddRepository<TData>() where TData : class                       // scoped IDataRepository<TData>
public DataBuilder AddRepository<TService, [DynamicallyAccessedMembers(PublicConstructors)] TImplementation>()
    where TService : class, IDataRepository where TImplementation : class, TService // scoped custom repo
public DataBuilder AddInterceptor<[DynamicallyAccessedMembers(PublicConstructors)] TInterceptor>() where TInterceptor : class, IDataCommandInterceptor
public DataBuilder AddLogging(Action<DataCommandInterceptorOptions>? configure = null)
```
What `AddXData` registers per database (from `DataBuilder.Apply`):
| Service | Lifetime | Implementation |
|---|---|---|
| `IDataSqlMapper` | singleton (TryAdd) | `DataSqlMapper` |
| `IDataConnectionFactory` | singleton | `DataConnectionFactory` (owns the `DbDataSource` it creates from a connection string) |
| `IDataConnectionScopeFactory` | singleton | `new DataConnectionScopeFactory(factory, sqlDialect)` |
| `IDataConnectionScope` | **scoped** | `scopeFactory.CreateScope()` — one connection per DI scope (per HTTP request), opened lazily |
| `IDataSqlServiceAccessor` | singleton | builder of the connection's dialect (PostgreSQL -> `PostgreDataSqlBuilder` semantics) + mapper |
| `IDataUnitOfWork` | **scoped** | `new DataUnitOfWork(scope, accessor, interceptorChain)` — so IDataUnitOfWork is registered for you |
| `IDataRepository<T>` (per `AddRepository<T>`) | **scoped** | `new DataRepository<T>(scope, accessor, interceptorChain)` |
| interceptor chain (`IDataCommandInterceptor`) | always registered (carries telemetry) | `DataCommandInterceptorChain` |

Minimal Program.cs registration (README + AotProbe pattern, AotProbe validates it under Native AOT with
`ValidateOnBuild = true, ValidateScopes = true`):
```csharp
DbProviders.RegisterIfNotExists(DbProviders.PostgreSql.InvariantName, NpgsqlFactory.Instance);

builder.Services.AddXData(data => data
    .UsePostgreSql(builder.Configuration.GetConnectionString("Social")!)   // "Host=...;Database=...;Username=...;Password=..."
    .AddRepository<User>()
    .AddRepository<Friendship>()
    .AddLogging());                                                         // optional
```
Alternative with a data source you build (integration `DataSourceTests` / `Builder_OnEachDialect_RoundTrips`):
```csharp
NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);   // register it as a singleton so it is disposed
builder.Services.AddSingleton(dataSource);
builder.Services.AddXData(data => data.UseDataSource(dataSource, SqlDialect.PostgreSql).AddRepository<User>());
```
`UseDataSource` does NOT need `DbProviderFactories` registration (dialect is given explicitly).

Configuration-named connection string (README):
```json
{ "ConnectionStrings": { "Social": "Host=db;Database=social;Username=app;Password=...;Provider=Npgsql" } }
```
```csharp
builder.Services.AddXData(data => data.UseConnectionStringName("Social").AddRepository<User>());
```
`Provider=` is stripped before reaching Npgsql; a string without it -> `InvalidOperationException`. Backed by
`IDataConnectionFactoryProvider` (singleton `DataConnectionFactoryProvider(IConfiguration)`):
```csharp
IDataConnectionFactory GetFactory(string name);
IDataConnectionFactory GetFactory(string name, string providerInvariantName);   // when the string has no Provider=
bool TryGetFactory(string name, [NotNullWhen(true)] out IDataConnectionFactory? factory);
```

### 1c. Connection / scope interfaces (if you need them directly)
```csharp
public interface IDataConnectionFactory {
    string ProviderInvariantName { get; }  string ConnectionString { get; }  SqlDialect Dialect { get; }
    DbConnection CreateConnection();
    Task<DbConnection> CreateConnectionAsync(CancellationToken cancellationToken = default);
    Task<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default);
    DbConnection CreateOpenConnection();
}
public interface IDataConnectionScopeFactory {
    Task<IDataConnectionScope> CreateScopeAsync(CancellationToken cancellationToken = default);     // opens on first use
    Task<IDataConnectionScope> CreateOpenScopeAsync(CancellationToken cancellationToken = default); // opens now
    IDataConnectionScope CreateScope();
    IDataConnectionScope CreateOpenScope();
}
public interface IDataConnectionScope : IDisposable, IAsyncDisposable {
    DbConnection Connection { get; }  SqlDialect Dialect { get; }
    IDataTransaction? CurrentTransaction { get; }  bool HasActiveTransaction { get; }
    Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default);
    IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified);
    Task<IDataTransaction> BeginSavepointAsync(string? name = null, CancellationToken cancellationToken = default);
    IDataTransaction BeginSavepoint(string? name = null);
    ValueTask EnsureOpenAsync(CancellationToken cancellationToken = default);   // reopens a Broken connection
    void EnsureOpen();
    DbCommand CreateCommand();                          // bound to the scope's current transaction
    DbCommand CreateCommand(SqlQueryResult queryResult);
}
```
Concrete ctors: `DataConnectionFactory(DbDataSource dataSource, SqlDialect dialect)`,
`DataConnectionFactory(string providerInvariantName, string connectionString)`,
`DataConnectionFactory(string providerInvariantName, string connectionString, SqlDialect dialect)`,
`DataConnectionScope(DbConnection connection, SqlDialect dialect)`,
`DataConnectionScopeFactory(IDataConnectionFactory connectionFactory, SqlDialectDefinition? definition = null)`,
`DataSqlServiceAccessor(IDataSqlBuilder dataSqlBuilder, IDataSqlMapper dataSqlMapper)`, `new PostgreDataSqlBuilder()`,
`new PostgreDataSqlBuilder(DataSqlBuilderOptions? options)`, `new DataSqlMapper()`.

### 1d. SqlDialect selection
`public enum SqlDialect { SqlServer, PostgreSql, MySql, Oracle, SQLite }`. With `UsePostgreSql`/`UseConnectionStringName`
it is derived from the provider name (`DbProviders.GetDialect("Npgsql") == SqlDialect.PostgreSql`); with
`UseDataSource` you pass it. Custom: `class MyPg : PostgreSqlDialect { override ... }` + `.UseSqlDialect(new MyPg())`.
PostgreSQL dialect: parameter prefix `@`, identifiers ALWAYS quoted `"Name"`, `LIMIT/OFFSET`, `TRUE/FALSE`,
IN-list max 10000, sets >= 200 values bound as an array `= ANY(@p0)`, savepoint name max 63.

### 1e. Finer-grained `AddXData*` (only if not using `AddXData`)
```csharp
services.AddXDataConnectionPostgreSql(connectionString);   // TryAddSingleton<IDataConnectionFactory>
services.AddXDataPostgreSqlBuilder();
services.AddXDataSqlMapper();
services.AddXDataUnitOfWork();      // TryAdd scope factory, scoped IDataConnectionScope, accessor; Scoped<IDataUnitOfWork>
services.AddXDataRepository<User>(ServiceLifetime.Scoped);  // ServiceDescriptor(typeof(IDataRepository<User>), typeof(DataRepository<User>)), transient by default
```
Prefer `AddXData(...).AddRepository<T>()`: it builds repositories with explicit `new` (what AotProbe validates).

---------------------------------------------------------------------------------------------------------------------

## 2. Mapping a table: `[DataRecord]`

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class DataRecordAttribute : Attribute { public DataRecordAttribute(); public DataRecordAttribute(Type recordType); public Type? RecordType { get; } }
```
The generator reads `[Table]`, `[Column]`, `[NotMapped]`, `[Key]` (else a property named `Id`), `[DatabaseGenerated]`,
`[Timestamp]`, `[ConcurrencyCheck]`, `[Required]` and nullable annotations. Type need NOT be `partial`.

Examples straight from the repo:
```csharp
// AotProbe/Program.cs (validated under PublishAot)
[DataRecord]
[Table("ProbeDocs")]
internal sealed class ProbeDoc
{
    [Key] public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    [ConcurrencyCheck] public int Version { get; set; }   // int/long with a set accessor (XDR004)
}

// System.Data.IntegrationTests/DialectTests.cs (runs on PostgreSQL)
[Table("Entries")]
[DataRecord]
public sealed class Entry
{
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }                          // key by name; skipped on INSERT, read back via RETURNING "Id"
    public string Name { get; set; } = "";
    public int Qty { get; set; }
    public string? Note { get; set; }
}
```
Column name: `[Column("name")]` first, else the property name. Table: `[Table("users", Schema = "social")]`, else the type name.
Enum: stored as underlying integer, or as its name with `[Column("Status", TypeName = "varchar(50)")]`.
Value objects in one column: `[DataValue] public readonly record struct UserId(Guid Value);` then `public UserId Id { get; set; }`.

What the generator emits (`System.Generators/DataRecordGenerator.Emitter.cs`): per record an
`internal sealed class {Name}DataRecordMetadata : global::System.Data.DataRecordMetadata<T>` in namespace
`System.Data.Generated` (constructor/columns/keys, row reader, GetValue/SetValue, version increment, `UnsafeAccessor`s for
init/required/non-public setters), plus one `[ModuleInitializer]` per assembly calling
`global::System.Data.DataRecords.Register(new ...DataRecordMetadata())`. Nothing is reflected at run time.
A type not registered -> `InvalidOperationException: 'Order' is not a data record: mark it [DataRecord] or add [assembly: DataRecord(typeof(Order))].`

Build diagnostics: XDR001 no callable public ctor; XDR002 property type not a column type (`[NotMapped]` it);
XDR003 generic/abstract/static/unreachable (private nested, file-local) type; XDR004 bad `[ConcurrencyCheck]`;
XDR005 (warning) DB-generated column without setter; XDR006 two properties -> same column.

AOT requirements: entity must be `[DataRecord]` (also any type read via `QueryRawAsync<T>` that is not a scalar).
Projections need no declaration, but under AOT/trim project into a **constructor** (`Select(u => new UserView(u.Id, u.Name))`);
anonymous types / object initializers in expression trees raise `[RequiresUnreferencedCode]` warnings in YOUR code.
Row read: columns matched by name ignoring case; parameterless ctor + setters, else widest public ctor whose parameters
all match columns. NULL for a non-nullable value ctor parameter -> `InvalidCastException`.

---------------------------------------------------------------------------------------------------------------------

## 3. Repositories

### 3a. `IDataRepository<TData>` (namespace `System.Data`; `where TData : class`; `: IDataRepository : IDisposable, IAsyncDisposable`)
```csharp
IAsyncEnumerable<TResult> QueryAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
IAsyncPagedEnumerable<TResult> QueryPagedAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<TResult> QuerySingleAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<TResult?> QuerySingleOrDefaultAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<TResult> QueryFirstAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<TResult?> QueryFirstOrDefaultAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<long> CountAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
Task<bool> ExistsAsync<TResult>(IDataQuery<TData, TResult> query, CancellationToken cancellationToken = default);
IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Func<Common.DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Linq.Expressions.Expression<Func<TData, TResult>> selector, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
Task<int> ExecuteAsync(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default);
Task<int> InsertAsync(TData data, CancellationToken cancellationToken = default);              // generated cols read back
Task<int> InsertAsync(IEnumerable<TData> data, CancellationToken cancellationToken = default);  // batched; own tx if several statements
Task<TIdentity> InsertAsync<TIdentity>(TData data, CancellationToken cancellationToken = default);
Task<int> UpdateAsync(IDataQuery<TData, TData> query, DataUpdater<TData> updater, CancellationToken cancellationToken = default);
Task<int> DeleteAsync(IDataQuery<TData, TData> query, CancellationToken cancellationToken = default);
Task UpdateAsync(TData entity, CancellationToken cancellationToken = default);   // by key + concurrency tokens; DBConcurrencyException
Task DeleteAsync(TData entity, CancellationToken cancellationToken = default);   // idem
```
`QuerySingle*` -> `InvalidOperationException("Sequence contains more than one element.")`; `QuerySingleAsync`/`QueryFirstAsync`
on none -> `InvalidOperationException("Sequence contains no elements.")`.
Update/Delete by query reject joins, ordering, grouping, Having, Distinct, Skip/Take/Top -> `NotSupportedException`; a
query without `Where` touches every row.

Concrete: `public class DataRepository<TData>(IDataConnectionScope connectionScope, IDataSqlServiceAccessor dataSqlService, IDataCommandInterceptor? interceptor = null)`
(+ `DataRepository(Func<IDataConnectionScope> connectionScopeFactory, ...)` which owns its scope). Methods are `virtual`.

### 3b. Building queries: `DataQuery` / `DataQueryBuilder<TData>` (immutable — always reassign: `q = q.Where(...)`, analyzer XDQ004)
```csharp
public static DataQueryBuilder<TData> For<TData>() where TData : class
public static DataQueryBuilder<TData> For<TData>(DataQuerySource source) where TData : class
// DataQueryBuilder<TData>:
Where(Expression<Func<TData, bool>>)  Where<TJoin>(Expression<Func<TData, TJoin, bool>>)  OrWhere(...)  WhereNot(...)
InnerJoin<TJoin>(...)  LeftJoin<TJoin>(...)  RightJoin  FullJoin  CrossJoin<TJoin>(string? tableAlias = null)
OrderBy<TKey>(Expression<Func<TData, TKey>>)  OrderByDescending<TKey>(...)  ThenBy<TKey>(...)  ThenByDescending<TKey>(...)
Skip(int count)  Take(int count)  Top(int count)  Page(int pageIndex /*zero-based*/, int pageSize)  Distinct()
GroupBy<TKey>(...)  Having(...)
public DataQuery<TData, TResult> Select<TResult>(Expression<Func<TData, TResult>> selector)
public DataQuery<TData, TData> Build()
// result: public sealed record DataQuery<TData, TResult> : IDataQuery<TData, TResult>
```
`Top` + `Skip/Take/Page` -> `InvalidOperationException`; negative/zero size -> `ArgumentOutOfRangeException`.

### 3c. CRUD examples
```csharp
// insert (AotProbe; Entry with Identity: Id filled from RETURNING)
await docs.InsertAsync(new ProbeDoc { Id = 1, Title = "one" });
int newId = await entries.InsertAsync<int>(new Entry { Name = "a", Qty = 1 });      // returns + sets identity
await products.InsertAsync([new ProbeProduct { Id = 1, Price = 10m }, new ProbeProduct { Id = 2, Price = 20m }]);

// read one
IDataQuery<ProbeDoc, ProbeDoc> byId = DataQuery.For<ProbeDoc>().Where(doc => doc.Id == 1).Build();
ProbeDoc mine = await docs.QuerySingleAsync(byId);
User? user = await users.QuerySingleOrDefaultAsync(DataQuery.For<User>().Where(u => u.Email == email).Build(), ct);

// stream + project into a ctor (AOT friendly)
IAsyncEnumerable<ProbeDocView> views = docs.QueryAsync(DataQuery.For<ProbeDoc>().Select(doc => new ProbeDocView(doc.Id, doc.Title)), ct);
List<ProbeDocView> list = await views.ToListAsync(ct);     // System.Linq.AsyncEnumerable (.NET 11)

// filter + order + page (README)
DataQuery<Order, OrderSummary> query = DataQuery.For<Order>()
    .Where(order => order.CustomerId == customerId && order.IsDeleted == false)
    .OrderByDescending(order => order.CreatedAt)
    .Page(pageIndex, pageSize)                 // or .Skip(n).Take(m)
    .Select(order => new OrderSummary(order.Id, order.Total));
IAsyncEnumerable<OrderSummary> orders = repository.QueryAsync(query);

// optional filter in the predicate (closure-only branches are simplified away)
Status? status = request.Status;
q = q.Where(a => status == null || a.Status == status.Value);

// count / exists
long count = await repository.CountAsync(DataQuery.For<Order>().Where(o => o.CustomerId == customerId).Build());
bool taken = await users.ExistsAsync(DataQuery.For<User>().Where(u => u.Email == email).Build(), ct);

// update by query
DataUpdater<Order> updater = DataUpdater.For<Order>()
    .SetProperty(order => order.Status, OrderStatus.Paid)
    .SetProperty(order => order.UpdatedAt, DateTime.UtcNow);
await repository.UpdateAsync(DataQuery.For<Order>().Where(o => o.Id == orderId).Build(), updater, ct);
//   DataUpdater<TData>.SetProperty<TProperty>(Expression<Func<TData,TProperty>> property, TProperty value)
//   DataUpdater<TData>.SetProperty<TProperty>(Expression<Func<TData,TProperty>> property, Expression<Func<TData,TProperty>> valueExpression)

// delete by query / by entity
await repository.DeleteAsync(DataQuery.For<Order>().Where(o => o.Id == orderId).Build(), ct);
theirs.Title = "theirs"; await docs.UpdateAsync(theirs);   // UPDATE ... SET ..., "Version" = "Version" + 1 WHERE "Id"=@p AND "Version"=@p
await docs.DeleteAsync(theirs);                            // stale -> DBConcurrencyException
```

### 3d. Paging with total: `IAsyncPagedEnumerable<T>` (System.Collections.Generic)
```csharp
public interface IAsyncPagedEnumerable<out T> : IAsyncEnumerable<T>, IAsyncDisposable {
    new IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default);
    Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default);
    IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy);
}
// DataRepositoryPagedTests:
IAsyncPagedEnumerable<Tally> page = repo.QueryPagedAsync(DataQuery.For<Tally>().OrderBy(t => t.Id).Skip(0).Take(2).Build());
List<Tally> items = await page.ToListAsync();
Pagination p = await page.GetPaginationAsync();   // p.TotalCount, p.CurrentPage, p.PageSize  -> (3, 1, 2)
```
Total comes from `COUNT(*) OVER()` on the page query itself (one command, whether the pagination is asked before or after
the enumeration); DISTINCT, GROUP BY, an aggregate without GROUP BY, `ForUpdateSkipLocked`, compiled queries and an empty
page beyond the first use a separate COUNT. Asked first, the pagination keeps the page's reader open for the enumeration:
`await using` the sequence, or enumerate it, before the next query on the scope. Note: a bare `.ConfigureAwait(false)` on it is ambiguous — use `.WithCancellation(ct).ConfigureAwait(false)`.

### 3e. Custom repositories + generated registration
```csharp
public interface IUserRepository : IDataRepository<User> { Task<User?> FindByEmailAsync(string email, CancellationToken ct); }
public sealed class UserRepository(IDataConnectionScope scope, IDataSqlServiceAccessor sql, IDataCommandInterceptor? interceptor = null)
    : DataRepository<User>(scope, sql, interceptor), IUserRepository { ... }
// register via the builder (gets this DB's scope/accessor/interceptor):
services.AddXData(d => d.UsePostgreSql(cs).AddRepository<IUserRepository, UserRepository>());
// or the generated, internal extension emitted for an assembly declaring sealed non-generic repository classes:
services.AddXDataRepositoriesGenerated();   // (ServiceLifetime lifetime = ServiceLifetime.Scoped), TryAdd per repository interface
```
`DataBuilder.AddRepository<TService,TImpl>` reads ctor parameter types (kept by `[DynamicallyAccessedMembers]`) and uses
`ActivatorUtilities`; `AddRepository<T>()` uses plain `new` — the safest under AOT.

---------------------------------------------------------------------------------------------------------------------

## 4. Compiled queries, `[DataQueryArgs]`, raw SQL

### 4a. Compiled queries (translate once, bind per call; ~100 ns bind vs ~2.5 µs build)
```csharp
public static CompiledDataQuery<TData, TResult> Compile<TData, TResult>(Func<DataQuery<TData, TResult>> factory)
public static CompiledDataQuery<TData, TArg, TResult> Compile<TData, TArg, TResult>(Func<DataQueryArgs<TArg>, DataQuery<TData, TResult>> factory) // args.Value
public static CompiledDataQuery<TData, TArgs, TResult> Compile<TData, TArgs, TResult>(Func<TArgs, DataQuery<TData, TResult>> factory) where TArgs : IDataQueryArgs
public static CompiledDataQuery<TData, TArg1, TArg2, TResult> Compile<...>(Func<DataQueryArgs<TArg1, TArg2>, DataQuery<TData, TResult>> factory) // args.Value1/Value2 ... up to 8
// CompiledDataQuery<...>.Bind(args...) -> IBoundDataQuery<TData, TResult> (an IDataQuery accepted by EVERY repository method)
// CompiledDataQueryBase: IDataQuery<TData,TResult> Template { get; }  void Prepare(IDataSqlBuilder builder) (eager SQL)
```
`[DataQueryArgs]` (class/struct, must be `partial`, not generic/abstract):
```csharp
[DataQueryArgs]   // generator emits IDataQueryArgs, object?[] ReadSlots(), and a [ModuleInitializer] DataQueryArgs.Register<T>(...)
public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize);

private static readonly CompiledDataQuery<Product, ProductFilter, ProductDto> ActiveAbove =
    DataQuery.Compile<Product, ProductFilter, ProductDto>(args =>
        DataQuery.For<Product>()
            .Where(p => p.IsActive && p.Price > args.MinPrice && p.CategoryId == args.CategoryId)
            .OrderBy(p => p.Name)
            .Page(args.PageIndex, args.PageSize)               // int slots -> LIMIT @p / OFFSET @p
            .Select(p => new ProductDto(p.Id, p.Name, p.Price)));

await foreach (ProductDto dto in repository.QueryAsync(ActiveAbove, new ProductFilter(100m, categoryId, pageIndex, 20), ct)) { }
```
Generated extension overloads on `IDataRepository<TData>` (class `System.Data.CompiledDataQueryExtensions`, arity 0..8):
`QueryAsync`, `QueryFirstOrDefaultAsync`, `QuerySingleOrDefaultAsync`, `CountAsync` with signature
`(this IDataRepository<TData> repository, CompiledDataQuery<TData, TArg..., TResult> query, TArg arg..., CancellationToken cancellationToken = default)`.
For other operations: `repository.QuerySingleAsync(compiled.Bind(...))`, `QueryPagedAsync(compiled.Bind(...))`, `DeleteAsync(compiled.Bind(...))`.

AotProbe (generic holder, executed on SQLite under AOT):
```csharp
CompiledDataQuery<ProbeProduct, decimal, int, ProbeProduct> pricedOver = DataQuery.Compile<ProbeProduct, decimal, int, ProbeProduct>(args =>
    DataQuery.For<ProbeProduct>().Where(product => product.Price > args.Value1).OrderBy(product => product.Id).Take(args.Value2).Build());
List<ProbeProduct> bound = await products.QueryAsync(pricedOver.Bind(15m, 10)).ToListAsync();
long n = await products.CountAsync(pricedOver.Bind(5m, 10));
```
Rules: a slot can't supply an `IN` set; `Take(args.Size - 1)` throws; nullable slot bound to null compares `IS NULL`
(`CompiledNullSlot_MatchesNull` on PostgreSQL); hand registration `DataQueryArgs.Register<T>(placeholderFactory, slotNames)`.
Errors: XDQ001 not partial, XDQ002 generic/abstract, XDQ003 int property neither ctor param nor settable.

### 4b. Raw SQL
- `repository.ExecuteAsync(sql, parameters?)` -> rows affected (any non-query; DDL returns -1 from Npgsql).
- `repository.QueryRawAsync<T>(sql, parameters?)` (T = scalar or `[DataRecord]`), `QueryRawAsync(sql, DbDataReader => T)`.
- Parameters: `public readonly record struct SqlParameter { required string Name; object? Value; Type? Type; ParameterDirection Direction; int Size; byte Precision; byte Scale; }`
```csharp
int n = await users.ExecuteAsync(
    "INSERT INTO \"Blocks\" (\"BlockerId\", \"BlockedId\") VALUES (@a, @b) ON CONFLICT DO NOTHING",
    [new SqlParameter { Name = "a", Value = me }, new SqlParameter { Name = "b", Value = them }], ct);
await foreach (string name in users.QueryRawAsync("SELECT \"Name\" FROM \"Users\"", (DbDataReader r) => r.GetString(0))) { }
```
Schema at startup (no dedicated "script" API; use the scope's command — bound to no transaction here):
```csharp
await using (IDataConnectionScope scope = await app.Services.GetRequiredService<IDataConnectionScopeFactory>().CreateOpenScopeAsync())
await using (DbCommand command = scope.CreateCommand())
{
    command.CommandText = SchemaSql;          // multi-statement text without parameters is fine on Npgsql
    await command.ExecuteNonQueryAsync();
}
```
(`IDataConnectionScopeFactory` is a non-keyed singleton registered by `AddXData`.) Integration-test equivalent:
`DatabaseFixture.ExecuteAsync(string sql)` = `Connection.CreateCommand(); CommandText = sql; ExecuteNonQueryAsync()`.

---------------------------------------------------------------------------------------------------------------------

## 5. Transactions

```csharp
public interface IDataUnitOfWork : IDisposable, IAsyncDisposable {
    IDataConnectionScope ConnectionScope { get; }
    IDataTransaction? CurrentTransaction { get; }
    bool HasActiveTransaction { get; }
    IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class;     // one per type, disposed with the UoW
    Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default);
    IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified);
}
public interface IDataTransaction : IDisposable, IAsyncDisposable {
    DbTransaction DbTransaction { get; }  IsolationLevel IsolationLevel { get; }
    bool IsCompleted { get; }  bool IsCommitted { get; }  bool IsRolledBack { get; }
    Task CommitAsync(CancellationToken cancellationToken = default);  void Commit();
    Task RollbackAsync(CancellationToken cancellationToken = default); void Rollback();
    void OnCommitted(Action callback);    // runs after the outermost commit, never on rollback
}
```
How a repository joins: `AddXData` registers ONE scoped `IDataConnectionScope`; the scoped `IDataUnitOfWork` and every
`AddRepository<T>()` repository of that DI scope receive it. `DataConnectionScope.CreateCommand()` sets
`command.Transaction = _currentTransaction.DbTransaction` when one is active — so injected repositories are inside the
transaction automatically. (A repository registered with a `Func<IServiceProvider, IDataConnectionScope>` factory has
its OWN connection and does not join.)
```csharp
// README / integration Builder_OnEachDialect_RoundTrips (PostgreSQL)
public sealed class PlaceOrder(IDataUnitOfWork unitOfWork, IDataRepository<Order> orders)
{
    public async Task HandleAsync(Order order, OrderLine line, CancellationToken cancellationToken)
    {
        await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);
        await orders.InsertAsync(order, cancellationToken);                                  // injected: same connection + tx
        await unitOfWork.GetRepository<OrderLine>().InsertAsync(line, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }   // disposing an uncommitted transaction rolls it back: `await using` is the whole error path
}
```
Nesting: `BeginTransactionAsync` while one is active returns a participant (same `DbTransaction`); its commit is a no-op;
its rollback/dispose-without-commit marks the outer rollback-only -> outer `CommitAsync` rolls back and throws
`InvalidOperationException` (`JoinedTransaction_InnerRollback_NothingPersisted`). Asking another isolation level while
active -> `InvalidOperationException`. Savepoints: `await unitOfWork.ConnectionScope.BeginSavepointAsync("name")` —
rollback undoes only work since; commit releases; name `[A-Za-z_][A-Za-z0-9_]*`, <= 63 chars on PostgreSQL.
One scope = one connection = one command at a time: never run two queries of the same request concurrently.
Outside DI: `new DataUnitOfWork(IDataConnectionScope scope, IDataSqlServiceAccessor accessor, IDataCommandInterceptor? i = null)` (borrows the scope)
or `new DataUnitOfWork(IDataConnectionScopeFactory factory, IDataSqlServiceAccessor accessor, ...)` (owns a new scope).

---------------------------------------------------------------------------------------------------------------------

## 6. Unique constraint violations -> 409

The library does NOT wrap provider exceptions. Every execution path is `catch (Exception e) { await observation.FailAsync(e); throw; }`
(`DataRepository.cs`), so Npgsql's own exception surfaces unchanged: `Npgsql.PostgresException` (: `NpgsqlException` : `DbException`),
`SqlState == "23505"` (`PostgresErrorCodes.UniqueViolation`), `ConstraintName` = the index/constraint name.
No test in the repo covers this — it follows from the code. Library-own exceptions: `DBConcurrencyException`
(stale update/delete by entity), `InvalidOperationException` (no/many rows, rollback-only commit, not a data record),
`NotSupportedException` (untranslatable expression). Interceptors/logging never change the outcome.
```csharp
try { await users.InsertAsync(user, ct); }
catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
{
    return TypedResults.Conflict();   // e.ConstraintName tells which unique index (e.g. "ux_users_email")
}
```
PostgreSQL pitfall: after any failed statement INSIDE a transaction, the transaction is aborted (25P02) — only rollback
works. Either let `await using` roll back and return 409, wrap the insert in a savepoint, or use
`INSERT ... ON CONFLICT DO NOTHING` via `ExecuteAsync` and check the returned row count (0 = conflict).
A multi-statement `InsertAsync(IEnumerable<T>)` that owns its transaction rolls back and rethrows the original exception.

---------------------------------------------------------------------------------------------------------------------

## 7. How the PostgreSQL integration tests set up (System.Data.IntegrationTests/Support/DatabaseFixture.cs)

```csharp
public sealed class PostgreSqlFixture : DatabaseFixture
{
    public override SqlDialect Dialect => SqlDialect.PostgreSql;
    public override IDataSqlBuilder Builder { get; } = new PostgreDataSqlBuilder();
    public override DialectDdl Ddl { get; } = new("integer", "text", "numeric(18,4)", "timestamp", "uuid", "boolean",
        "integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY");
    public override string Q(string identifier) => $"\"{identifier}\"";
    protected override string ProviderName => "Npgsql";
    protected override DbProviderFactory Factory => NpgsqlFactory.Instance;
    protected override IContainer CreateContainer() => new PostgreSqlBuilder("postgres:16-alpine").Build();
    protected override string ConnectionString(IContainer container) => ((PostgreSqlContainer)container).GetConnectionString();
}
// DatabaseFixture.InitializeAsync:
DbProviders.RegisterIfNotExists(ProviderName, Factory);
_container = CreateContainer(); await _container.StartAsync();
_connection = Factory.CreateConnection()!;
FullConnectionString = ConnectionString(_container);          // keep it: providers strip the password from an opened connection
_connection.ConnectionString = FullConnectionString; await _connection.OpenAsync();
Scope = new DataConnectionScope(_connection, Dialect);
public DataRepository<T> Repository<T>(IDataCommandInterceptor? interceptor = null) where T : class
    => new(Scope, new DataSqlServiceAccessor(Builder, Mapper), interceptor);
// schema: drop-if-exists then create, quoted identifiers
public async Task RecreateAsync(string table, string createStatement)
{
    try { await ExecuteAsync($"DROP TABLE {Q(table)}"); } catch (DbException) { /* did not exist */ }
    await ExecuteAsync(createStatement);
}
```
DDL used against PostgreSQL:
```sql
CREATE TABLE "Pets" ("Id" integer PRIMARY KEY, "Name" text NOT NULL)
CREATE TABLE "Entries" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "Name" text NOT NULL, "Qty" integer NOT NULL, "Note" text NULL)
CREATE TABLE "Samples" ("Id" integer PRIMARY KEY, "Name" text NOT NULL, "Price" numeric(18,4) NOT NULL, "Created" timestamp NOT NULL, "Token" uuid NOT NULL, "Active" boolean NOT NULL, "Parent" integer NULL)
CREATE TABLE "Generated" ("Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, "Name" text NOT NULL, "Upper" text GENERATED ALWAYS AS (upper("Name")) STORED, "Stamp" bytea NULL, "Version" integer NOT NULL)
```
DI variant on PostgreSQL (`DialectTests.Builder_OnEachDialect_RoundTrips`):
```csharp
var services = new ServiceCollection();
services.AddXData(data => data
    .UseDataSource(Db.ProviderFactory.CreateDataSource(Db.FullConnectionString), Db.Dialect)   // NpgsqlFactory -> NpgsqlDataSource
    .AddRepository<Entry>());
await using ServiceProvider provider = services.BuildServiceProvider();
await using (AsyncServiceScope scope = provider.CreateAsyncScope())
{
    IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
    await using IDataTransaction transaction = await unitOfWork.BeginTransactionAsync();
    await scope.ServiceProvider.GetRequiredService<IDataRepository<Entry>>().InsertAsync(new Entry { Name = "built", Qty = 1 });
    await transaction.CommitAsync();
}
```
Data source variant (`DataSourceTests.NpgsqlDataSource_BackedFactory_RunsARepository`):
```csharp
await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(db.FullConnectionString);
using var factory = new DataConnectionFactory(dataSource, SqlDialect.PostgreSql);
await using IDataConnectionScope scope = await new DataConnectionScopeFactory(factory).CreateScopeAsync();
using var repository = new DataRepository<Pet>(scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper()));
await repository.InsertAsync(new Pet { Id = 1, Name = "Rex" });
Pet pet = await repository.QuerySingleAsync(DataQuery.For<Pet>().Where(p => p.Id == 1).Build());
```
Test project references: `Npgsql`, `Testcontainers.PostgreSql`, `Microsoft.Extensions.DependencyInjection`, and
`System.Generators` as `OutputItemType="Analyzer" ReferenceOutputAssembly="false"` (package consumers get it via Xpandables.Data).

---------------------------------------------------------------------------------------------------------------------

## 8. Pitfalls

1. **Identifier case.** The PostgreSQL builder ALWAYS quotes: `"Users"."Email"`. PostgreSQL folds unquoted DDL names to
   lower case, so `CREATE TABLE Users (Email text)` creates `users.email` and the generated `"Users"`/`"Email"` will NOT
   match (`42P01`/`42703`). Either quote with exact casing in DDL (as the tests do), or map to lower-case names:
   `[Table("users")]`, `[Column("email")]`, `[Column("created_at")]`.
2. **DateTime.** PostgreSQL map: `DateTime -> DbType.DateTime` (Npgsql `timestamptz`, UTC only). The binder switches a
   non-UTC `DateTime` to `DbType.DateTime2` (`timestamp`). Use `DateTime.UtcNow` with `timestamptz` columns; on read
   `timestamptz` comes back `Kind=Utc`, `timestamp` `Kind=Unspecified`.
3. **DateTimeOffset.** Bound as `DbType.DateTimeOffset` -> `timestamptz`; Npgsql (6+) rejects a non-zero offset: write
   `DateTimeOffset.UtcNow` (or `.ToUniversalTime()`). Read: Npgsql returns a UTC `DateTime`, converted to a
   `DateTimeOffset` with offset 0 (`DataScalarConverter`; an `Unspecified` DateTime is treated as UTC, not server local).
4. **DateOnly / TimeOnly.** Not in the DbType table -> `DbType.Object`, Npgsql infers `date`/`time` from the value. Read:
   provider gives `DateTime`, converted with `DateOnly.FromDateTime`. Column type `date`.
5. **Guid.** `DbType.Guid` -> `uuid`, read with `GetGuid` (typed, no boxing). Not DB-generated unless you mark it
   `[DatabaseGenerated(Identity)]` + `DEFAULT gen_random_uuid()`; simplest: assign `Guid.CreateVersion7()` in code. A
   property named `Id` is the key without `[Key]`.
6. **Case-insensitive unique e-mail.** Index: `CREATE UNIQUE INDEX ux_users_email ON "Users" (lower("Email"));`.
   Query so it can use that index: `Where(u => u.Email.ToLower() == normalized)` emits `LOWER("Email") = @p0`;
   `string.Equals(u.Email, e, StringComparison.OrdinalIgnoreCase)` emits `(LOWER(a) = LOWER(b))`; but
   `Contains/StartsWith(..., OrdinalIgnoreCase)` emits `ILIKE`. Simplest: store e-mail already lower-cased
   (`email.ToLowerInvariant()`), plain unique index, plain `==`. Violations -> `PostgresException` 23505 (section 6).
7. **`!=` and NULL.** Default `NullSemantics.Relational`: `p.Nick != "x"` drops NULL rows. For C# semantics:
   `.ConfigureSqlBuilder(o => o.NullSemantics = NullSemantics.CSharp)`.
8. **Immutable builder.** `q.Where(...)` without reassigning is lost (XDQ004 error). `UpdateAsync/DeleteAsync` by query
   without `Where` affect all rows; with paging/order -> `NotSupportedException` (select keys first, then `ids.Contains(x.Id)`).
9. **AOT.** Only `[DataRecord]` types are materialized; projections into constructors (records), not anonymous types or
   object initializers. `DataQuery.For` keeps decimal operators. `UseDataSource`/`UsePostgreSql` + `AddRepository<T>()`
   is the AOT-validated path (AotProbe, `ValidateOnBuild`). Npgsql: for trimming consider `NpgsqlSlimDataSourceBuilder`
   and pass `.Build()` to `UseDataSource(..., SqlDialect.PostgreSql)` (Npgsql guidance, not exercised in this repo).
10. **Concurrency token.** `[ConcurrencyCheck] public int Version { get; set; }` — incremented in SQL and on the instance;
    not undone by a rollback (reload after rollback). Stale -> `DBConcurrencyException` (System.Data).
11. **Scope = one connection.** Don't run two commands of the same request concurrently (no MARS on Npgsql); don't hold an
    `IAsyncEnumerable` from `QueryAsync` open while issuing another command on the same scope — materialize first.
12. **Identity.** `integer GENERATED BY DEFAULT AS IDENTITY` + `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]`
    -> `INSERT ... RETURNING "Id"`, the entity's `Id` is set after `InsertAsync`. Use `bigint`/`long` for big tables.
13. **Parameter names in raw SQL.** PostgreSQL prefix is `@`; give `SqlParameter.Name` without or with `@` (Npgsql
    accepts both); the generated SQL names them `@p0, @p1...` in placeholder order.
