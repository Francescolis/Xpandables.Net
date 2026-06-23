# 📦 Xpandables.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Data.svg)](https://www.nuget.org/packages/Xpandables.Data)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Data.svg)](https://www.nuget.org/packages/Xpandables.Data)

**Provider-agnostic ADO.NET data access layer with LINQ expression-to-SQL translation, repository and unit-of-work patterns**

[Features](#-key-features) • [Getting Started](#-getting-started) • [SQL Builders](#-sql-builders) • [Repositories](#-repositories) • [Unit of Work](#-unit-of-work) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.Data** provides a complete ADO.NET data access framework supporting **SQL Server, PostgreSQL, MySQL, Oracle, and SQLite**. It translates LINQ expression trees into parameterized SQL for each dialect, manages connections and transactions through scoped factories, and implements the repository and unit-of-work patterns with full async support and AOT compatibility.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Data
```

Also install the required provider package for your database:

```bash
dotnet add package Microsoft.Data.SqlClient       # SQL Server
dotnet add package Npgsql                          # PostgreSQL
dotnet add package MySqlConnector                  # MySQL
dotnet add package Oracle.ManagedDataAccess.Client # Oracle
dotnet add package Microsoft.Data.Sqlite           # SQLite
```

---

## 🗃️ SQL Builders

Each database dialect has its own SQL builder that handles quoting, parameter prefixes, pagination, and identity retrieval:

```csharp
using System.Data;

IDataSqlBuilder builder = new MsDataSqlBuilder(); // or PostgreDataSqlBuilder, MyDataSqlBuilder, etc.

// Build queries from specifications
var spec = DataSpecification.For<Order>()
    .Where(o => o.Status == "Active")
    .OrderByDescending(o => o.CreatedOn)
    .Skip(0).Take(20)
    .Select(o => new { o.Id, o.Total });

SqlQueryResult result = builder.BuildSelect(spec);
// result.Sql    → "SELECT o.Id, o.Total FROM Orders o WHERE o.Status = @p0 ORDER BY o.CreatedOn DESC OFFSET 0 ROWS FETCH NEXT 20 ROWS ONLY"
// result.Parameters → [{ Name = "@p0", Value = "Active" }]
```

### Dialect-specific behavior

| Dialect | Builder | Prefix | Quote | Pagination | Identity |
|---------|---------|--------|-------|------------|---------|
| SQL Server | `MsDataSqlBuilder` | `@` | `[identifier]` | OFFSET/FETCH | SCOPE_IDENTITY |
| PostgreSQL | `PostgreDataSqlBuilder` | `@` | `"identifier"` | LIMIT/OFFSET | RETURNING |
| MySQL | `MyDataSqlBuilder` | `@` | `` `identifier` `` | LIMIT/OFFSET | RETURNING |
| Oracle | `OracleDataSqlBuilder` | `:` | `"identifier"` | OFFSET/FETCH | RETURNING INTO |
| SQLite | `LiteDataSqlBuilder` | `@` | `"identifier"` | LIMIT/OFFSET | RETURNING |

---

## 📦 Repositories

```csharp
public class Order
{
    [Key]
    public int Id { get; set; }
    public string? CustomerId { get; set; }
    public decimal Total { get; set; }
    public string? Status { get; set; }
    public DateTime CreatedOn { get; set; }
}

// Define a repository
public interface IOrderRepository : IDataRepository<Order> { }

public sealed class OrderRepository : DataRepository<Order>, IOrderRepository
{
    public OrderRepository(IDataConnectionScope scope) : base(scope) { }
}

// Use the repository
await using var repo = new OrderRepository(scope);

// Query with specification
var spec = DataSpecification.For<Order>()
    .Where(o => o.CustomerId == "CUST-001")
    .Select(o => new { o.Id, o.Total });

var orders = await repo.QueryAsync(spec);

// Query single
var order = await repo.QuerySingleOrDefaultAsync<Order>(o => o.Id == 42);

// Insert
var newOrder = new Order { CustomerId = "CUST-001", Total = 99.95m, Status = "Pending" };
await repo.InsertAsync(newOrder);

// Insert with identity retrieval
await repo.InsertAsync(newOrder, o => o.Id); // newOrder.Id is populated

// Update
var update = DataUpdater.For<Order>()
    .SetProperty(o => o.Status, o => "Shipped");
await repo.UpdateAsync(update, o => o.Id == 42);

// Delete
await repo.DeleteAsync(o => o.Id == 42);

// Count / Exists
int count = await repo.CountAsync(o => o.Status == "Active");
bool exists = await repo.ExistsAsync(o => o.CustomerId == "CUST-001");
```

---

## 🔄 Unit of Work

```csharp
using System.Data;

// Create scope and unit of work
await using IDataConnectionScope scope = connectionScopeFactory.CreateScope();
await scope.EnsureOpenAsync();
await using IDataUnitOfWork uow = new DataUnitOfWork(scope);

// Begin transaction
await uow.BeginTransactionAsync();

try
{
    var orderRepo = uow.GetRepository<Order>();
    var itemRepo = uow.GetRepository<OrderItem>();

    await orderRepo.InsertAsync(order);
    await itemRepo.InsertAsync(order.Items);

    await uow.CurrentTransaction!.CommitAsync();
}
catch
{
    await uow.CurrentTransaction?.RollbackAsync();
    throw;
}
```

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;
using System.Data;

var builder = WebApplication.CreateBuilder(args);

// Register SQL Server data services
builder.Services.AddXDataMsSqlBuilder();
builder.Services.AddXDataConnectionMsSqlServer(
    builder.Configuration.GetConnectionString("DefaultConnection")!);
builder.Services.AddXDataConnectionScope();
builder.Services.AddXDataUnitOfWork();
builder.Services.AddXDataRepository<Order, OrderRepository>();

// Or scan all repositories
builder.Services.AddXDataRepositories(typeof(Order).Assembly);
```

### Available DI methods

| Method | Description |
|--------|-------------|
| `AddXDataMsSqlBuilder` / `PostgreSqlBuilder` / `MySqlBuilder` | Register dialect-specific SQL builder |
| `AddXDataConnectionMsSqlServer(connectionString)` | Register connection factory for SQL Server |
| `AddXDataConnectionPostgreSql(connectionString)` | Register connection factory for PostgreSQL |
| `AddXDataConnectionMySql(connectionString)` | Register connection factory for MySQL |
| `AddXDataConnectionOracle(connectionString)` | Register connection factory for Oracle |
| `AddXDataConnectionSQLite(connectionString)` | Register connection factory for SQLite |
| `AddXDataConnectionScope()` | Register scoped connection scope |
| `AddXDataUnitOfWork()` | Register scoped unit of work |
| `AddXDataRepository<TEntity, TRepository>()` | Register typed repository |
| `AddXDataRepositories(assemblies)` | Assembly-scan and register all repositories |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Data` | `DataRepository<T>`, `DataUnitOfWork`, `DataConnectionScope`, `DataTransaction`, `IDataSqlBuilder`, `MsDataSqlBuilder`, `PostgreDataSqlBuilder`, `MyDataSqlBuilder`, `OracleDataSqlBuilder`, `LiteDataSqlBuilder`, `DataSqlMapper`, `DataSpecification`, `DataUpdater`, `DataCommandInterceptor`, `SqlDialect`, `DbProviders`, `SqlFunctions` |
| `Microsoft.Extensions.DependencyInjection` | `IDataExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
