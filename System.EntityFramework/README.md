# System.EntityFramework

`Xpandables.EntityFramework` provides Entity Framework Core infrastructure for .NET 10 applications.

## Installation

```bash
dotnet add package Xpandables.EntityFramework
```

The package references `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational`.

## Features

- `DataContext`, a `DbContext` base class that stamps `IEntity` timestamps when saving and soft-deletes removed entities.
- `IEntity` and `Entity<TKey>` base contracts.
- `IEntityRepository` and `EntityRepository` abstractions.
- `IEntityUnitOfWork<TContext>` and `EntityUnitOfWork<TContext>`.
- Timestamps and soft delete with a named query filter (`SoftDeleteQueryFilter`).
- Synchronous and asynchronous transactions, external transaction enlistment, and `SaveChanges` execution-strategy support.
- Dependency injection extensions in `Microsoft.Extensions.DependencyInjection`.

## Basic Usage

```csharp
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;

public sealed class Order : Entity<int>
{
    public string Number { get; set; } = string.Empty;
}

public sealed class OrdersContext(DbContextOptions<OrdersContext> options)
    : DataContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

services.AddXDataContext<OrdersContext>(options =>
    options.UseSqlServer(connectionString));
```

`Entity<TKey>` carries the key (`KeyId`, `[Key]`) and the `IEntity` timestamps.

## Entity Lifecycle

When the context saves (`SaveChanges`, `SaveChangesAsync`, through the unit of work or not), `DataContext` sets:

- `CreatedOn` on an added `IEntity`;
- `UpdatedOn` on a modified one, including one attached with `Update()` without being loaded;
- `DeletedOn` on a removed one, which is **soft-deleted** (below).

## Soft Delete

A type is soft-deletable when the root of its hierarchy implements `IEntity` and maps `DeletedOn` (and is not owned):
`Entity<TKey>` and its derived types are. `Remove()` on such an entity does not delete the row: only `DeletedOn` is
written. The other columns of an entity removed without being loaded (`Remove(new Order { KeyId = 1 })`) are kept, and a
concurrency token is still checked. Once saved, the entity leaves the context, as a deleted one does (`Find`, `Local`
and loaded navigations no longer return it; saved with `acceptAllChangesOnSuccess: false`, it stays tracked). Its
dependents are untouched, foreign keys included: `DataContext` sets `ChangeTracker.CascadeDeleteTiming` to
`OnSaveChanges`, so EF Core no longer applies a cascade as soon as `Remove()` is called; remove or soft-delete the
dependents yourself if they must go too. Any other type, a principal that is not soft-deletable included, is deleted
(and cascades) when saving.

A named query filter, `SoftDeleteQueryFilter.Name` (`"Xpandables.SoftDelete"`), hides soft-deleted rows from every query
on a soft-deletable type, `ExecuteUpdate` and `ExecuteDelete` included:

```csharp
var orders = await context.Orders.ToListAsync();                                              // not deleted
var all = await context.Orders.IgnoreQueryFilters().ToListAsync();                            // every filter off
var withDeleted = await context.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ToListAsync(); // this one off

await context.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name])
    .Where(o => o.KeyId == 1).ExecuteDeleteAsync();                                           // a real delete (a purge)
```

- Name your own filters on these types (`HasQueryFilter("Tenant", …)`): EF Core 10 cannot combine an anonymous filter
  with named ones, and the model build reports the entity type to change.
- A context that overrides `ConfigureConventions` must call `base.ConfigureConventions(configurationBuilder)`: the filter
  is added by a convention registered there.
- A required dependent of a soft-deletable principal: EF Core warns that the filter can hide the principal; make the
  relationship optional or filter the dependent too.

## Saving

`IEntityUnitOfWork.SaveChanges` / `SaveChangesAsync` save the context, which runs the save through its execution
strategy:

- outside a transaction, EF Core wraps the save in its own transaction and accepts the changes only once it succeeded,
  so an attempt the strategy retries saves them again (no extra transaction is opened);
- inside a transaction you began (`BeginTransaction*`, `UseTransaction*`), the save joins it. With a retrying strategy
  (SQL Server's `EnableRetryOnFailure`, …), EF Core requires the whole transaction to run inside the strategy:

```csharp
await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
{
    await using var transaction = await unitOfWork.BeginTransactionAsync();
    // …
    await unitOfWork.SaveChangesAsync();
    await transaction.CommitAsync();
});
```

EF Core's exceptions are not wrapped: catch `DbUpdateConcurrencyException` for a concurrency conflict and
`DbUpdateException` for a rejected save.

## Repositories

`IEntityUnitOfWork.GetRepository<TRepository>()`:

1. returns the registered repository (class or interface) from the container;
2. otherwise builds an unregistered class with its dependencies from the container: through a constructor that takes the
   context, given the unit of work's context, or else through one whose parameters all come from the container (a
   parameterless one, for instance);
3. throws `InvalidOperationException` for an unregistered interface or abstract type, naming `AddXEntityRepository`.

A repository that implements `IDataContextReceiver<TContext>` (as `EntityRepository` and `EntityRepository<TContext>`
do) then receives the unit of work's context, so every repository of a unit of work shares one context.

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

## Native AOT

**This package does not support Native AOT.** It is the one library in the solution that does not set `IsAotCompatible`, and it is excluded from the solution's AOT acceptance gate.

The reason is EF Core rather than anything in this assembly: EF Core compiles queries at run time, which Native AOT cannot do. That applies however this package is used, so no amount of care in the calling code removes it. The `DataContext` constructors are annotated `[RequiresDynamicCode]` and `[RequiresUnreferencedCode]` to make the cost visible at the call site.

For a trimmed or Native AOT deployment, use `Xpandables.Data` instead — it is ADO.NET based, carries no EF dependency, and is covered by the AOT gate.

## Package Namespace

The public types are in the `Microsoft.EntityFramework` namespace.

## License

Apache License 2.0. See [LICENSE](../LICENSE).
