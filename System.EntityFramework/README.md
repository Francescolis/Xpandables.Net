# System.EntityFramework

`Xpandables.EntityFramework` provides Entity Framework Core infrastructure for .NET 10 applications.

## Installation

```bash
dotnet add package Xpandables.EntityFramework
```

The package references `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational`.

## Features

- `DataContext`, a `DbContext` base class that updates `IEntity` timestamps as entities are tracked or changed.
- `IEntity` and `Entity` base contracts.
- `IEntityRepository` and `EntityRepository` abstractions.
- `IEntityUnitOfWork<TContext>` and `EntityUnitOfWork<TContext>`.
- Synchronous and asynchronous transactions, external transaction enlistment, and `SaveChanges` execution-strategy support.
- Dependency injection extensions in `Microsoft.EntityFramework`.

## Basic Usage

```csharp
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;

public sealed class Order : Entity
{
    public string Number { get; set; } = string.Empty;
}

public sealed class OrdersContext(DbContextOptions<OrdersContext> options)
    : DataContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

services.AddDbContext<OrdersContext>(options =>
    options.UseSqlServer(connectionString));
```

Repositories are created through `EntityUnitOfWork<TContext>` and receive the same context instance. `SaveChangesAsync` creates and commits a transaction when no current transaction exists; an existing transaction is reused.

## Dependency Injection

Register a context, the default unit of work, and the application's repositories:

```csharp
using Microsoft.EntityFramework;
using Microsoft.Extensions.DependencyInjection;

services.AddXDataContext<OrdersContext>(options =>
    options.UseSqlServer(connectionString));

services.AddXEntityUnitOfWorkDefault<OrdersContext>();
services.AddXEntityRepository<IOrderRepository, OrderRepository>();
```

`AddXDataContext<TContext>` uses scoped context and options lifetimes by default. Use `AddXDataContextFactory<TContext>` when application code requires an `IDbContextFactory<TContext>`.

```csharp
services.AddXDataContextFactory<OrdersContext>((_, options) =>
    options.UseSqlServer(connectionString));
```

The available registrations are:

| Method | Registration |
|---|---|
| `AddXDataContext<TContext>` | Registers a scoped `DataContext` subclass through EF Core |
| `AddXDataContextFactory<TContext>` | Registers an EF Core context factory |
| `AddXEntityUnitOfWorkDefault<TContext>` | Registers `IEntityUnitOfWork<TContext>` and `IEntityUnitOfWork` using `EntityUnitOfWork<TContext>` |
| `AddXEntityUnitOfWork<TUnitOfWork>` | Registers a custom unit of work |
| `AddXEntityUnitOfWorkKeyed<TUnitOfWork>(key)` | Registers a keyed custom unit of work |
| `AddXEntityRepository<TService, TImplementation>` | Registers one repository implementation |
| `AddXEntityRepositories(lifetime, assemblies)` | Reflection-scans sealed repository implementations |

Assembly scanning relies on reflection and is not suitable for trimmed or Native AOT applications. Prefer explicit registrations for those deployments.

## Entity Lifecycle

`DataContext` sets:

- `CreatedOn` when a non-query entity implementing `IEntity` is added.
- `UpdatedOn` when an `IEntity` becomes modified.
- `DeletedOn` when an `IEntity` becomes deleted.

## Package Namespace

The public types are in the `Microsoft.EntityFramework` namespace.

## License

Apache License 2.0. See [LICENSE](../LICENSE).
