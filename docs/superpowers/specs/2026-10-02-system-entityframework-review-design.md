# System.EntityFramework review — design

Roadmap step 5: the review of Xpandables.EntityFramework (System.EntityFramework).

## Context

- **Size and tests:** the library is about 1,000 lines and has no test project. Nothing in the repository consumes it.
- **Archive:** `archive/10.1.0-wip` holds nothing substantive for it, only a suppression removal and a version bump.
- **Standing rules:** no `[Obsolete]`; breaking changes are free but documented in BREAKING-CHANGES, MIGRATION and CHANGELOG; every finding, minors included, is fixed.

## Owner rulings (2026-10-02)

- **Keep the current shape and AOT posture; only improve the library.** `IsAotCompatible` stays false (EF Core is not AOT-safe) and no generator is added. These stay:
  - the `DataContext` constructor annotations;
  - `ActivatorUtilities` in `GetRepository`;
  - `AddXDataContext` and `AddXDataContextFactory`;
  - the assembly scan `AddXEntityRepositories(…, assemblies)`;
  - the `(Type, Type)[]` overload.
- **Deletion is soft, with a filter.** `Remove()` on an `IEntity` updates `DeletedOn` instead of deleting the row. A query filter hides deleted rows; `IgnoreQueryFilters()` shows them.

## Changes

### 1. Timestamps and soft delete (`DataContext`)

**Stamping moves to save time.** The `ChangeTracker.Tracked` / `StateChanged` handlers and the `Dispose` override are removed. `DataContext` overrides `SaveChanges(bool)` and `SaveChangesAsync(bool, CancellationToken)`. Both call one private `StampEntities()` before the base call.

`StampEntities()` walks `ChangeTracker.Entries<IEntity>()` once. It reads the clock once per save (`DateTime.UtcNow`) and handles each entry by state:
- **Added:** sets `CreatedOn`.
- **Modified:** sets `UpdatedOn`.
- **Deleted:** when the type maps a `DeletedOn` property, sets the entry back to `Unchanged`, sets `DeletedOn` to now
  and marks only that property modified. The row is updated, not deleted, and removing an untracked stub
  (`Remove(new Order { KeyId = 1 })`) does not blank its other columns; a concurrency token is still checked. A type
  without a mapped `DeletedOn` is deleted as before.

**The old approach failed in four ways:**
- An entity attached with `Update()` or `Remove()` without being tracked first fired `Tracked` with its final state. `StateChanged` never fired for it, so it got no stamp.
- Stamping inside `StateChanged` while `DetectChanges` ran was fragile.
- The `Dispose` override unsubscribed the handlers, so a context returned to a pool (`AddDbContextPool`) lost them for its next lease.
- `DeletedOn` was set on a row about to be deleted.

**Query filter.** A model-finalizing convention, `SoftDeleteQueryFilterConvention`, is registered by `DataContext.ConfigureConventions`. A derived context that overrides `ConfigureConventions` must call `base`; the XML docs and README say so.
- **Applies to:** every entity type that is the root of its hierarchy (`BaseType == null`), whose CLR type implements `IEntity`, and that maps a `DeletedOn` property.
- **Adds:** the named filter `SoftDeleteQueryFilter.Name` (`"Xpandables.SoftDelete"`), `e => e.DeletedOn == null`, built with `Expression` from the mapped property.
- **Order:** it works whatever order the application configures its model in.
- **Query side:** `IgnoreQueryFilters()` shows deleted rows, and `IgnoreQueryFilters([SoftDeleteQueryFilter.Name])` drops only this filter (EF Core 10 named filters).
- **To verify during implementation:**
  - that an application's own filter coexists with this one (a named filter, and an anonymous one);
  - which navigation and required-relationship warnings EF Core raises.

  The README documents both outcomes.

**Cascades.** `DataContext` sets `ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges`. A cascade applied
when `Remove()` is called (EF Core's default) would already have nulled the foreign keys of the dependents of an entity
that soft delete keeps. Soft delete therefore affects the removed entity only: its dependents are untouched, foreign
keys included. A principal that is not soft-deletable still cascades, at save time. The README documents both.

**Public surface:** `SoftDeleteQueryFilter.Name` is a public constant on a new public static class `SoftDeleteQueryFilter`.

### 2. Saving (`EntityUnitOfWork<TContext>`)

`SaveChanges` and `SaveChangesAsync` no longer open their own transaction, and no longer wrap exceptions.

- **With a current transaction** (`Database.CurrentTransaction` not null, opened by the caller), they call the context's `SaveChanges` directly: the save joins it. With a retrying strategy, EF Core itself requires the caller to run the whole transaction (begin, save, commit) inside `Database.CreateExecutionStrategy()`; the README says so.
- **Without one,** they run the context's `SaveChanges` through `Database.CreateExecutionStrategy()`. EF Core already wraps a save in a transaction. The old code saved with changes accepted before its own commit, so a transient failure at commit was retried with nothing left to save.
- **Exceptions:** `DbUpdateException` and `DbUpdateConcurrencyException` propagate as they are. Wrapping them in `InvalidOperationException` hid concurrency conflicts from applications. The interface docs list the real exceptions.

### 3. `GetRepository<TRepository>()`

`ActivatorUtilities` is kept. The method resolves in this order:
1. **Registered repository (class or interface):** resolved from the scope's provider, which used to be ignored for a class.
2. **Unregistered interface:** `InvalidOperationException` naming the interface and `AddXEntityRepository<TRepository, TImplementation>()`.
3. **Unregistered class:** built through a factory cached per repository type (`ActivatorUtilities.CreateFactory`, created once):
   - a constructor that takes the context type wins, and the unit of work's context is given to it;
   - otherwise the factory takes no given argument, and every parameter comes from the provider.

   A class with only a parameterless constructor used to fail, because `ActivatorUtilities` was handed a context it could not place.

Whatever the path, a repository that implements `IDataContextReceiver<TContext>` then receives the unit of work's context. The error message no longer mentions the nonexistent "InjectAmbientContext". The cache is a `static class RepositoryFactory<TRepository, TContext>`, so there is no per-call constructor lookup.

### 4. Minor fixes

- **Constraint:** `IEntityUnitOfWork<TContext> where TContext : DataContext`; it was `class`, unlike its only implementation.
- **Disposal:**
  - `ObjectDisposedException` names the unit of work (`ThrowIf(IsDisposed, this)`).
  - `DisposeAsync(bool)` drops its dead code and `async`.
  - The `CA2213` suppression with a `<Pending>` justification becomes a real justification: the context belongs to the container.
- **Docs:**
  - the `IDbTransaction` mentions become `IDbContextTransaction`;
  - the `/// ///` typo is fixed;
  - the `EntityRepository` remarks become accurate.
- **README:**
  - samples use `Entity<TKey>`, since there is no non-generic `Entity`;
  - it documents soft delete, the filter, saving and the exceptions;
  - it documents the `GetRepository` rules;
  - it documents the AOT stance: not AOT-compatible, because EF Core is not.
- **Version:** 10.0.15 → 10.1.0.

### 5. Tests: `System.EntityFramework.Tests` (new)

- **Setup:** xUnit, EF Core SQLite in memory (`Microsoft.EntityFrameworkCore.Sqlite` 10.0.11, one open connection per test). The project is added to `Xpandables.Net.slnx`. Tests run in Docker.
- **Coverage:**
  - **Timestamps:**
    - CreatedOn on Add;
    - UpdatedOn on a tracked change;
    - UpdatedOn on `Update()` of an untracked entity;
    - DeletedOn on `Remove()` of an untracked entity.
  - **Soft delete:**
    - the row survives;
    - queries hide it;
    - `IgnoreQueryFilters()` shows it;
    - the named overload shows it;
    - the dependents of a soft-deleted entity keep their foreign key.
  - **Pooling:** a pooled context still stamps on its second lease.
  - **Saving:**
    - without a transaction;
    - inside a user transaction with a retrying strategy;
    - a `DbUpdateConcurrencyException` propagates unwrapped.
  - **`GetRepository`:**
    - registered class and interface;
    - unregistered class with a context constructor;
    - unregistered class with a parameterless constructor and a receiver;
    - unregistered interface (clear error);
    - context given to a receiver;
    - the factory cached.
  - **Guards:** a public API snapshot (`Xpandables.EntityFramework.approved.txt`) and `NoObsoleteMemberTests`, as for the other libraries.

### 6. Documentation

- **BREAKING-CHANGES.md:**
  - soft delete and the filter;
  - no extra transaction;
  - unwrapped exceptions;
  - the constraint change;
  - `GetRepository` resolving registered classes;
  - the `Dispose` override removed.
- **MIGRATION.md:**
  - hard delete: use `ExecuteDelete`, or `IgnoreQueryFilters` plus manual handling;
  - catching `InvalidOperationException` around save: catch `DbUpdateException`;
  - a context overriding `ConfigureConventions` must call `base`.
- **CHANGELOG.md:** one entry.
- **Memory:** the status line.

## Verification

Docker `green.sh` for System.EntityFramework and System.EntityFramework.Tests: 0 warnings, every test passes. Then one final Opus review of the whole branch, read-only, and every finding is fixed.
