# System.EntityFramework

`Xpandables.EntityFramework` provides Entity Framework Core infrastructure for .NET 11 applications.

## Installation

```bash
dotnet add package Xpandables.EntityFramework
```

The package references `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational`. Add the EF Core
provider of your database, for example `dotnet add package Microsoft.EntityFrameworkCore.SqlServer` for the
`UseSqlServer` samples below.

## Features

- `DataContext`, a `DbContext` base class that stamps `IEntity` timestamps when saving and soft-deletes removed entities.
- `IEntity`, `IEntity<TKey>` and the `Entity<TKey>` base class.
- `IEntityRepository`, `EntityRepository` and `EntityRepository<TContext>`.
- `IEntityUnitOfWork`, `IEntityUnitOfWork<TContext>` and `EntityUnitOfWork<TContext>`.
- Timestamps and soft delete with a named query filter (`SoftDeleteQueryFilter`).
- Synchronous and asynchronous transactions, external transaction enlistment, and `SaveChanges` execution-strategy support.
- Dependency injection extensions in `Microsoft.Extensions.DependencyInjection`.

## Basic Usage

```csharp
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

## Entities

- `IEntity` declares `KeyId` (as `object`), `CreatedOn`, `UpdatedOn`, `DeletedOn` and `IsDeleted`.
- `IEntity<TKey>` (`TKey : notnull, IComparable`) adds a typed `KeyId`; its `object` view is hidden from IntelliSense and
  ignored by `System.Text.Json`.
- `Entity<TKey>` implements it: `KeyId` is `required`, `init`-only and marked `[Key]`; `CreatedOn` starts at
  `DateTime.UtcNow`; `UpdatedOn` and `DeletedOn` start `null`; `IsDeleted` is `DeletedOn.HasValue`.

## Entity Lifecycle

When the context saves (`SaveChanges`, `SaveChangesAsync`, through the unit of work or not), `DataContext` sets, with one
UTC timestamp per save, read from the `TimeProvider` passed to its constructor (`TimeProvider.System` by default):

- `CreatedOn` on an added `IEntity`;
- `UpdatedOn` on a modified one, including one attached with `Update()` without being loaded (only `UpdatedOn` is
  marked modified in addition to what EF Core detected). `CreatedOn` is never written for a modified entity;
- `DeletedOn` on a removed one, which is **soft-deleted** (below).

An entity whose `DeletedOn` goes from `null` to a value (set by your code) is a soft delete, not an update: it does not
get `UpdatedOn`.

## Soft Delete

A type is soft-deletable when the root of its hierarchy implements `IEntity` and maps `DeletedOn` (and is not owned):
`Entity<TKey>` and its derived types are. `Remove()` on such an entity does not delete the row: only `DeletedOn` is
written. The other columns of an entity removed without being loaded (`Remove(new Order { KeyId = 1 })`) are kept, and a
concurrency token is still checked. Once saved, the entity leaves the context, as a deleted one does (`Find`, `Local`
and loaded navigations do not return it afterwards; saved with `acceptAllChangesOnSuccess: false`, it stays tracked).

Its dependents are untouched, foreign keys included: `DataContext` sets `ChangeTracker.CascadeDeleteTiming` to
`OnSaveChanges`, so EF Core does not apply a cascade as soon as `Remove()` is called; remove or soft-delete the
dependents yourself if they must go too. Any other type, a principal that is not soft-deletable included, is deleted
(and cascades) when saving.

A named query filter, `SoftDeleteQueryFilter.Name` (`"Xpandables.SoftDelete"`), hides soft-deleted rows from every query
on a soft-deletable type, `ExecuteUpdate` and `ExecuteDelete` included. It is added to the root of each hierarchy once
the model is complete, whatever order the model was configured in:

```csharp
var orders = await context.Orders.ToListAsync();                                              // not deleted
var all = await context.Orders.IgnoreQueryFilters().ToListAsync();                            // every filter off
var withDeleted = await context.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ToListAsync(); // this one off

await context.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name])
    .Where(o => o.KeyId == 1).ExecuteDeleteAsync();                                           // a real delete (a purge)
```

- Name your own filters on these types (`HasQueryFilter("Tenant", …)`): EF Core 10 cannot combine an anonymous filter
  with named ones, and building the model throws `InvalidOperationException` naming the entity type to change.
- A context that overrides `ConfigureConventions` must call `base.ConfigureConventions(configurationBuilder)`: the filter
  is added by a convention registered there.
- A required dependent of a soft-deletable principal: EF Core warns that the filter can hide the principal; make the
  relationship optional or filter the dependent too.

## Saving

`IEntityUnitOfWork.SaveChanges` / `SaveChangesAsync` save the context, which runs the save through its execution
strategy. The unit of work opens no transaction of its own:

- outside a transaction, EF Core wraps the save in its own transaction and accepts the changes only once it succeeded,
  so an attempt the strategy retries saves them again;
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

An entity saved as `Modified` — a disconnected entity passed to `Update()` included — keeps its stored `CreatedOn`: only
`UpdatedOn` is stamped. `ExecuteUpdate`/`ExecuteDelete` bypass the context: they stamp nothing and delete rows physically,
soft-delete filter or not.

### Transactions

| Method | Description |
|---|---|
| `BeginTransaction()` / `BeginTransactionAsync(cancellationToken)` | Begins a transaction on the context's connection (`Database.BeginTransaction*`) |
| `UseTransaction(transaction)` / `UseTransactionAsync(transaction, cancellationToken)` | Enlists the context in an existing `DbTransaction`; throws `ArgumentNullException` for `null`, `InvalidOperationException` if EF Core returns no transaction |

The returned `IDbContextTransaction` is yours to commit, roll back and dispose. Disposing it never commits: disposing a
transaction begun with `BeginTransaction*` without committing it rolls it back. An external `DbTransaction` stays under
the control of its owner: disposing what `UseTransaction*` returned releases the context from it without disposing it.

### Lifetime

The unit of work does not own the context: disposing it (`Dispose`, `DisposeAsync`) leaves the context to the container
that created it. Once disposed, `GetRepository`, the transaction methods and the saves throw `ObjectDisposedException`; derived classes can override
`Dispose(bool)` / `DisposeAsync(bool)` and read `IsDisposed`.

## Repositories

`IEntityRepository` is the marker of repository types; it declares `SaveChangesAsync(cancellationToken)`.

`EntityRepository` (over `DataContext`) and `EntityRepository<TContext>` (typed `Context`) are base classes:

- the context comes from the constructor, or from the unit of work through `IDataContextReceiver<TContext>.Receive`;
- `Context` throws `InvalidOperationException` when neither has provided it;
- `SaveChangesAsync` saves the context, as the unit of work does.

`IEntityUnitOfWork.GetRepository<TRepository>()`:

1. returns the registered repository (class or interface) from the container;
2. otherwise builds an unregistered class with its dependencies from the container: through a constructor that takes the
   context, given the unit of work's context, or else through one whose parameters all come from the container (a
   parameterless one, for instance). The constructor is looked up once per repository type;
3. throws `InvalidOperationException` for an unregistered interface or abstract type, naming `AddXEntityRepository`, and
   for a class it cannot build, naming the constructors it accepts.

A repository that implements `IDataContextReceiver<TContext>` (as `EntityRepository` and `EntityRepository<TContext>`
do) then receives the unit of work's context, so every repository of a unit of work shares one context.

```csharp
public interface IOrderRepository : IEntityRepository
{
    Task<Order?> FindAsync(int id, CancellationToken cancellationToken = default);
}

public sealed class OrderRepository : EntityRepository<OrdersContext>, IOrderRepository
{
    public Task<Order?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        Context.Orders.FirstOrDefaultAsync(o => o.KeyId == id, cancellationToken);
}

IOrderRepository orders = unitOfWork.GetRepository<IOrderRepository>();
```

## Paging

`ToAsyncPagedEnumerable()` over an EF Core query reads the page and its total in one command: each row carries the count
of the query without its page, a scalar subquery EF Core inlines and the database computes once. Whenever the pagination
is asked, no second command runs while the page's reader is open, so Npgsql and SQL Server without MARS page as SQLite
does:

- asked before the enumeration (as `AsyncPagedResult` asks it), the pagination opens the page's reader and reads its
  first row; the reader stays open on that row, nothing buffered, and the enumeration goes on from it. Like any read in
  progress it holds the context's connection: enumerate the sequence or dispose it (`await using`) before the next query
  on the context. Disposing the sequence closes a reader no enumeration took; analyzer XDQ007 warns of a sequence whose
  pagination is read and which is neither enumerated nor disposed;
- asked during the enumeration, it waits for the page's first row;
- an empty first page has a total of 0; an empty page beyond the first is counted with `LongCountAsync` once its reader
  is closed; a keyset page is read with its total too. A page whose `Skip`/`Take` is not a constant is counted with
  `LongCountAsync` before its reader opens.

The extensions are in the `Microsoft.EntityFrameworkCore` namespace, in five forms: `()`,
`(strategy)`, `(cursorOptions)`, `(cursorOptions, strategy)` and `(cursorOptions, options)`, whose `PaginationOptions`
leave the total uncounted (`SkipTotal`) or sign the continuation token (`Protector`). A null cursor with a strategy is
passed by name, `(cursorOptions: null, strategy)`, or as a typed variable: a bare `null` is ambiguous with
`(paginationFactory, strategy)`. Pass the cursor by name and the strategy by position, `(cursorOptions: cursor, strategy)`:
naming both is ambiguous with `(strategy = Manual, cursorOptions = null)` of `System.Collections.Generic`.

```csharp
IAsyncPagedEnumerable<Order> page = context.Orders.OrderBy(order => order.KeyId).Skip(40).Take(20).ToAsyncPagedEnumerable();
Pagination pagination = await page.GetPaginationAsync(cancellationToken);
```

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

`AddXDataContext<TContext>` calls EF Core's `AddDbContext`, with scoped context and options lifetimes by default. Use
`AddXDataContextFactory<TContext>` when application code requires an `IDbContextFactory<TContext>`.

```csharp
services.AddXDataContextFactory<OrdersContext>((_, options) =>
    options.UseSqlServer(connectionString));
```

The available registrations are:

| Method | Registration |
|---|---|
| `AddXDataContext<TContext>(optionsAction, contextLifetime, optionsLifetime)` | A `DataContext` subclass through `AddDbContext` (both lifetimes default to `Scoped`) |
| `AddXDataContextFactory<TContext>(optionsAction, factoryLifetime)` | An EF Core context factory through `AddDbContextFactory` (`factoryLifetime` defaults to `Singleton`) |
| `AddXEntityUnitOfWorkDefault<TContext>()` | `IEntityUnitOfWork<TContext>` → `EntityUnitOfWork<TContext>` and `IEntityUnitOfWork` → the same instance (scoped) |
| `AddXEntityUnitOfWork<TUnitOfWork>()` | `IEntityUnitOfWork` → a custom unit of work (scoped) |
| `AddXEntityUnitOfWork<TInterface, TImplementation>()` | A custom unit of work contract and implementation (scoped) |
| `AddXEntityUnitOfWorkKeyed<TUnitOfWork>(key)` | `IEntityUnitOfWork` → a custom unit of work under a key (keyed scoped) |
| `AddXEntityUnitOfWorkKeyed<TInterface, TImplementation>(key)` | A custom contract and implementation under a key (keyed scoped) |
| `AddXEntityRepository<TRepository, TImplementation>(lifetime)` | One repository, replacing an earlier registration of `TRepository` (`lifetime` defaults to `Scoped`); the units of work are replaced the same way, so a second call registers nothing more |
| `AddXEntityRepositories(lifetime, (Type, Type), params (Type, Type)[])` | Explicit interface/implementation pairs, at least one (`TryAdd`); throws `ArgumentException` for a pair that does not implement `IEntityRepository` or does not match |
| `AddXEntityRepositories(lifetime, assembly, params assemblies)` | Reflection-scans the assemblies, at least one, for sealed repository classes and registers each against its interfaces derived from `IEntityRepository` (`TryAdd`) |

Assembly scanning relies on reflection (`[RequiresUnreferencedCode]`) and is not suitable for trimmed applications.
Prefer explicit registrations for those deployments.

## Native AOT

**This package does not support Native AOT.** It is not marked `IsAotCompatible`.

The reason is EF Core rather than anything in this assembly: EF Core compiles queries at run time, which Native AOT cannot do. That applies however this package is used, so no amount of care in the calling code removes it. The `DataContext` constructors are annotated `[RequiresDynamicCode]` and `[RequiresUnreferencedCode]` to make the cost visible at the call site.

For a trimmed or Native AOT deployment, use `Xpandables.Data` instead — it is ADO.NET based and carries no EF dependency.

## Package Namespace

The public types are in the `Microsoft.EntityFramework` namespace; the registration extensions are in
`Microsoft.Extensions.DependencyInjection` (`EntityServiceCollectionExtensions`).

## License

Apache License 2.0. See [LICENSE](../LICENSE.txt).
