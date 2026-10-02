# System.EntityFramework review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.EntityFramework 10.1.0 stamps and soft-deletes entities reliably, saves without losing changes on
retry or hiding concurrency conflicts, builds every kind of repository, and is covered by tests for the first time.

**Architecture:** The library keeps its shape (owner ruling). `DataContext` stamps entities in its `SaveChanges`
overrides instead of change-tracker events. A model-finalizing convention adds a named soft-delete query filter.
`EntityUnitOfWork` saves through the execution strategy only outside a user transaction and lets EF Core exceptions
through. `GetRepository` resolves registered repositories and builds the others through a per-type cached
`ActivatorUtilities` factory.

**Tech Stack:** .NET 10, C# latest, EF Core 10.0.11 (+ `Microsoft.EntityFrameworkCore.Sqlite` 10.0.11 for the tests),
xUnit 2.9.3, PublicApiGenerator 11.5.4, Docker (`mcr.microsoft.com/dotnet/sdk:10.0`).

**Spec:** `docs/superpowers/specs/2026-10-02-system-entityframework-review-design.md`

## Global Constraints

- **Owner rulings:** the current shape and AOT posture stay, and the work only improves the library.
  - `IsAotCompatible` stays false and no generator is added.
  - These stay: the `DataContext` constructor annotations, `ActivatorUtilities` in `GetRepository`,
    `AddXDataContext` / `AddXDataContextFactory`, the assembly scan `AddXEntityRepositories(…, assemblies)` and the
    `(Type, Type)[]` overload.
- **Deletion:** soft, with a filter: `Remove()` on an `IEntity` with a mapped `DeletedOn` updates `DeletedOn`; the named
  query filter `"Xpandables.SoftDelete"` hides deleted rows.
- **Forbidden:** no `[Obsolete]` and no `Justification = "<Pending>"`.
- **Breaking changes** are free (10.1.0 is unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md and
  CHANGELOG.md.
- **Builds and tests:** tests run in the .NET SDK container (`$W/green.sh`), and every project builds with 0 warnings
  (TreatWarningsAsErrors).
- **Commits:** end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Nothing is pushed. The owner chooses
  the merge.
- **Final review:** every finding is fixed, minors included.

## Review Focus

1. **`AutoDetectChangesEnabled` off.** With it disabled and an entity marked `Modified` or removed by hand, the stamps
   are still saved. (Task 3 test `Stamps_AreSavedWithAutomaticChangeDetectionOff`.)
2. **Derived entity types.** A derived type in a TPH hierarchy (`SpecialOrder : Order`) is soft-deleted and hidden
   through its root's filter. (Task 3 test `Remove_DerivedEntity_IsHiddenThroughTheRootFilter`.)
3. **Hard delete path.** `ExecuteDelete()` still deletes rows: it is the documented hard delete, and it bypasses the
   change tracker. (Task 3 test `ExecuteDelete_StillDeletesTheRow`.)
4. **Untracked stub.** Removing an untracked stub entity (`Remove(new Order { KeyId = 1 })`) keeps the row's other
   columns. (Task 3 test `Remove_UntrackedEntity_KeepsTheRowAndItsColumns`.)
5. **Async save.** `SaveChangesAsync` on the context stamps as the synchronous `SaveChanges` does. (Task 3 test
   `SaveChangesAsync_StampsAsSaveChangesDoes`.)

## Rulings taken while planning

- **P1 — Cascades (spec corrected before this plan).**
  - **Behaviour:** soft delete affects the removed entity only. `DataContext` sets
    `ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges`.
  - **Why:** EF Core's default `Immediate` timing nulls the foreign keys of optional dependents as soon as `Remove()` is
    called, before the entry can be turned back into an update.
  - **Model:** a Deleted entry becomes `Unchanged` with only `DeletedOn` modified, not `Modified` (which would rewrite
    every column of a stub).
- **P2 — Factory caching is not tested.** The spec's "the factory cached" test is dropped: the cache is an
  implementation detail with no observable behavior. The behaviors around it (each constructor shape) are tested.
- **P3 — Double change scan accepted.** The context's `SaveChanges` overrides let `Entries<IEntity>()` detect changes
  once, and EF Core's own save detects again. Turning detection off around the base call would break applications whose
  `SavingChanges` handlers modify entities.
  - `// ponytail: double DetectChanges per save; disable it around base.SaveChanges if a profile shows it.`

---

### Task 0: Workspace

**Files:** `.superpowers/sdd/2026-10-02-system-entityframework-review/{progress.md,green.sh}` (git-ignored)

- [ ] **Step 1: Workspace and ledger.**
  - Resolve the workspace with `sdd-workspace`.
  - Copy the scratchpad `green.sh` into it. It computes its own workspace from its path, and takes `LIBS`, `TESTS` and an
    optional filter.
  - Ledger first line: `# SDD ledger — plan: docs/superpowers/plans/2026-10-02-system-entityframework-review.md`, then
    P1–P3 as `Task 0: Ruling:` lines.
- [ ] **Step 2: Baseline.** Run `LIBS="System.EntityFramework/System.EntityFramework.csproj" TESTS="" bash $W/green.sh`.
  Expected: `System.EntityFramework: 0 Warning(s) 0 Error(s)`.

---

### Task 1: Test project, public API snapshot, no-`[Obsolete]` guard, version 10.1.0

**Files:**
- Create:
  - `System.EntityFramework.Tests/System.EntityFramework.Tests.csproj`
  - `System.EntityFramework.Tests/TestModel.cs`
  - `System.EntityFramework.Tests/PublicApiSnapshotTests.cs`
  - `System.EntityFramework.Tests/NoObsoleteMemberTests.cs`
  - `System.EntityFramework.Tests/PublicApi/Xpandables.EntityFramework.approved.txt`
- Modify: `Xpandables.Net.slnx` (add the test project), `System.EntityFramework/System.EntityFramework.csproj:66-69`
  (version)

**Interfaces:** Produces the test model every later task uses (`Order`, `SpecialOrder`, `Note`, `Ticket`, `ShopContext`,
`Shop.OpenConnection()`, `Shop.Create(...)`, `Shop.Seed(...)`, `Shop.Services(...)`, `RetryingStrategy`,
`FailFirstCommit`, `TransientTestException`) and the approved snapshot that later tasks update deliberately.

- [ ] **Step 1: The project.** Write `System.EntityFramework.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
    <Platforms>AnyCPU</Platforms>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="10.0.1">
      <PrivateAssets>all</PrivateAssets>
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
    </PackageReference>
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="10.0.11" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.9.0" />
    <PackageReference Include="PublicApiGenerator" Version="11.5.4" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.0">
      <PrivateAssets>all</PrivateAssets>
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
    </PackageReference>
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\System.EntityFramework\System.EntityFramework.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

  <ItemGroup>
    <AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
      <_Parameter1>EntityFrameworkTestsSourceDir</_Parameter1>
      <_Parameter2>$(MSBuildThisFileDirectory)</_Parameter2>
    </AssemblyAttribute>
  </ItemGroup>

</Project>
```

  In `Xpandables.Net.slnx`, add the following after the `System.EntityFramework` project entry, in the format of its
  siblings:

```xml
  <Project Path="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj">
    <Platform Solution="*|x64" Project="x64" />
  </Project>
```

- [ ] **Step 2: The test model.** Write `TestModel.cs`:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

public class Order : Entity<int>
{
	public string Name { get; set; } = string.Empty;

	public List<Note> Notes { get; } = [];
}

public sealed class SpecialOrder : Order
{
	public string Code { get; set; } = string.Empty;
}

/// <summary>Not an entity: an optional dependent of <see cref="Order"/>.</summary>
public sealed class Note
{
	public int Id { get; set; }

	public int? OrderId { get; set; }

	public string Text { get; set; } = string.Empty;
}

public sealed class Ticket : Entity<int>
{
	public string Title { get; set; } = string.Empty;

	[ConcurrencyCheck]
	public int Version { get; set; }
}

public class ShopContext(DbContextOptions options) : DataContext(options)
{
	public DbSet<Order> Orders => Set<Order>();

	public DbSet<Note> Notes => Set<Note>();

	public DbSet<Ticket> Tickets => Set<Ticket>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		base.OnModelCreating(modelBuilder);
		modelBuilder.Entity<SpecialOrder>();
	}
}

public sealed class TransientTestException() : Exception("transient");

/// <summary>A retrying strategy (SQLite has none): retries <see cref="TransientTestException"/>.</summary>
public sealed class RetryingStrategy(ExecutionStrategyDependencies dependencies) : ExecutionStrategy(dependencies, 3, TimeSpan.Zero)
{
	protected override bool ShouldRetryOn(Exception exception) => exception is TransientTestException;
}

/// <summary>Fails the first commit, as a transient fault at commit would.</summary>
public sealed class FailFirstCommit : DbTransactionInterceptor
{
	private int _commits;

	public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result) =>
		Interlocked.Increment(ref _commits) == 1 ? throw new TransientTestException() : result;

	public override ValueTask<InterceptionResult> TransactionCommittingAsync(
		DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
		Interlocked.Increment(ref _commits) == 1 ? throw new TransientTestException() : ValueTask.FromResult(result);
}

/// <summary>An in-memory SQLite database per test (one open connection keeps it alive).</summary>
internal static class Shop
{
	public static SqliteConnection OpenConnection()
	{
		SqliteConnection connection = new("DataSource=:memory:");
		connection.Open();
		return connection;
	}

	public static ShopContext Create(SqliteConnection connection) => Create(connection, options => new ShopContext(options));

	public static TContext Create<TContext>(SqliteConnection connection, Func<DbContextOptions, TContext> factory)
		where TContext : DbContext
	{
		TContext context = factory(new DbContextOptionsBuilder<TContext>().UseSqlite(connection).Options);
		context.Database.EnsureCreated();
		return context;
	}

	public static void Seed(SqliteConnection connection, params object[] entities)
	{
		using ShopContext context = Create(connection);
		context.AddRange(entities);
		context.SaveChanges();
	}

	/// <summary>A container with the context and the default unit of work; the schema is created.</summary>
	public static ServiceProvider Services(
		SqliteConnection connection,
		Action<Microsoft.EntityFrameworkCore.Infrastructure.SqliteDbContextOptionsBuilder>? sqlite = null,
		IInterceptor[]? interceptors = null,
		Action<IServiceCollection>? configure = null)
	{
		ServiceCollection services = new();
		services.AddXDataContext<ShopContext>(options =>
		{
			options.UseSqlite(connection, sqlite);
			if (interceptors is not null)
			{
				options.AddInterceptors(interceptors);
			}
		});
		services.AddXEntityUnitOfWorkDefault<ShopContext>();
		configure?.Invoke(services);

		ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		scope.ServiceProvider.GetRequiredService<ShopContext>().Database.EnsureCreated();
		return provider;
	}
}
```

- [ ] **Step 3: The guards.**
  - **`PublicApiSnapshotTests.cs`:** copy `System.Validations.Tests/PublicApiSnapshotTests.cs` (license header included)
    with these replacements:
    - namespace `System.EntityFramework.Tests`;
    - files `Xpandables.EntityFramework.approved.txt` / `.received.txt`;
    - `Snapshot(typeof(Microsoft.EntityFramework.DataContext).Assembly)`;
    - metadata key `EntityFrameworkTestsSourceDir`;
    - every "Xpandables.Validations" in the summary and the failure message → "Xpandables.EntityFramework";
    - the summary's "(System.Validations review)" → "(System.EntityFramework review)".
  - **`NoObsoleteMemberTests.cs`:** copy `System.Validations.Tests/NoObsoleteMemberTests.cs` with these replacements:
    - namespace `System.EntityFramework.Tests`;
    - test `XpandablesEntityFramework_DeclaresNoObsoleteMember`;
    - assembly `typeof(Microsoft.EntityFramework.DataContext).Assembly`.
- [ ] **Step 4: Run.**

```bash
LIBS="System.EntityFramework/System.EntityFramework.csproj" TESTS="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash $W/green.sh
```

  Expected: `PublicApi_MatchesTheApprovedSnapshot` FAILS and writes `PublicApi/Xpandables.EntityFramework.received.txt`
  (there is no approved file yet). Every other test passes.
- [ ] **Step 5: Approve and version.**
  - Read the received file (the current API) and rename it to `Xpandables.EntityFramework.approved.txt`.
  - In `System.EntityFramework.csproj`, set `Version`/`PackageVersion` to `10.1.0` and `AssemblyVersion`/`FileVersion`
    to `10.1.0.0`.
  - Rerun Step 4. Expected: all pass and 0 warnings.
- [ ] **Step 6: Commit.**

```bash
git add Xpandables.Net.slnx System.EntityFramework System.EntityFramework.Tests
git commit -m "System.EntityFramework 10.1.0: test project, public API snapshot and no-[Obsolete] guard"
```

---

### Task 2: Saving — no extra transaction, no strategy inside a user transaction, no wrapping

**Files:**
- Modify: `System.EntityFramework/EntityUnitOfWork.cs:146-216` (`SaveChangesAsync`, `SaveChanges`)
- Modify: `System.EntityFramework/IEntityUnitOfWork.cs` (the `SaveChanges*` docs)
- Test: create `System.EntityFramework.Tests/SavingTests.cs`

**Interfaces:** Consumes `Shop.Services(...)`, `RetryingStrategy`, `FailFirstCommit` and `Ticket` (Task 1).

- [ ] **Step 1: Write the failing tests.**

```csharp
using Microsoft.Data.Sqlite;
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

public sealed class SavingTests
{
	[Fact]
	public async Task SaveChangesAsync_WithoutATransaction_Saves()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		scope.ServiceProvider.GetRequiredService<ShopContext>().Orders.Add(new Order { KeyId = 1, Name = "a" });

		Assert.Equal(1, await unitOfWork.SaveChangesAsync());
	}

	[Fact] // review: a retrying strategy refuses to run inside a transaction the caller began
	public async Task SaveChangesAsync_InsideAUserTransactionWithARetryingStrategy_Saves()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection, sqlite => sqlite.ExecutionStrategy(dependencies => new RetryingStrategy(dependencies)));
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		ShopContext context = scope.ServiceProvider.GetRequiredService<ShopContext>();

		await using (IDbContextTransaction transaction = await unitOfWork.BeginTransactionAsync())
		{
			context.Orders.Add(new Order { KeyId = 1, Name = "a" });
			await unitOfWork.SaveChangesAsync();
			await transaction.CommitAsync();
		}

		Assert.Equal(1, await context.Orders.CountAsync());
	}

	[Fact] // review: the changes were accepted before the unit of work's own commit, so a retried commit saved nothing
	public async Task SaveChangesAsync_RetriedAfterAFailedCommit_SavesTheChanges()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(
			connection,
			sqlite => sqlite.ExecutionStrategy(dependencies => new RetryingStrategy(dependencies)),
			[new FailFirstCommit()]);
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		scope.ServiceProvider.GetRequiredService<ShopContext>().Orders.Add(new Order { KeyId = 1, Name = "a" });

		await unitOfWork.SaveChangesAsync();

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(1, await check.Orders.CountAsync());
	}

	[Fact] // review: DbUpdateConcurrencyException was wrapped in InvalidOperationException
	public async Task SaveChangesAsync_ConcurrencyConflict_PropagatesDbUpdateConcurrencyException()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		Shop.Seed(connection, new Ticket { KeyId = 1, Title = "a", Version = 1 });
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		ShopContext context = scope.ServiceProvider.GetRequiredService<ShopContext>();
		Ticket ticket = await context.Tickets.SingleAsync();
		await context.Database.ExecuteSqlAsync($"UPDATE Tickets SET Version = 5");
		ticket.Title = "b";

		await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => unitOfWork.SaveChangesAsync());
	}

	[Fact] // review: the synchronous path wrapped too
	public void SaveChanges_ConcurrencyConflict_PropagatesDbUpdateConcurrencyException()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		Shop.Seed(connection, new Ticket { KeyId = 1, Title = "a", Version = 1 });
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		ShopContext context = scope.ServiceProvider.GetRequiredService<ShopContext>();
		Ticket ticket = context.Tickets.Single();
		context.Database.ExecuteSql($"UPDATE Tickets SET Version = 5");
		ticket.Title = "b";

		Assert.Throws<DbUpdateConcurrencyException>(() => unitOfWork.SaveChanges());
	}
}
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash $W/green.sh "FullyQualifiedName~SavingTests"
```

  Expected:
  - `InsideAUserTransaction…`: `InvalidOperationException` (the strategy does not support user-initiated transactions).
  - `RetriedAfterAFailedCommit…`: count 0.
  - both `ConcurrencyConflict…`: `InvalidOperationException` instead of `DbUpdateConcurrencyException`.
  - `WithoutATransaction`: passes (a pin).
- [ ] **Step 3: Implement.** In `EntityUnitOfWork.cs`, replace the two methods:

```csharp
	/// <inheritdoc />
	public virtual Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();

		// Inside the caller's transaction the save is theirs to retry (EF Core refuses a retrying execution strategy
		// there); otherwise the strategy runs the save alone: EF Core already wraps it in a transaction, and its changes
		// are accepted only once it succeeded, so a retried attempt saves them again.
		return _context.Database.CurrentTransaction is not null
			? _context.SaveChangesAsync(cancellationToken)
			: _context.Database.CreateExecutionStrategy().ExecuteAsync(
				_context,
				static (context, token) => context.SaveChangesAsync(token),
				cancellationToken);
	}

	/// <inheritdoc />
	public virtual int SaveChanges()
	{
		ThrowIfDisposed();

		return _context.Database.CurrentTransaction is not null
			? _context.SaveChanges()
			: _context.Database.CreateExecutionStrategy().Execute(_context, static context => context.SaveChanges());
	}
```

  In `IEntityUnitOfWork.cs`:
  - Replace the `SaveChangesAsync` `<exception cref="InvalidOperationException">All exceptions related to the
    operation.</exception>` with:

```csharp
	/// <remarks>Outside a transaction the save runs through the context's execution strategy (EF Core wraps it in its
	/// own transaction); inside one, it runs as is. EF Core's exceptions are not wrapped.</remarks>
	/// <exception cref="DbUpdateConcurrencyException">A concurrency token did not match.</exception>
	/// <exception cref="DbUpdateException">The database rejected the changes.</exception>
```

  - Add the same two `<exception>` lines and the remark to `SaveChanges()`.
  - Add `using Microsoft.EntityFrameworkCore;`.
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole test project. Expected:
  PASS, 0 warnings. The snapshot is unchanged (no signature changed).
- [ ] **Step 5: Commit.**

```bash
git add System.EntityFramework System.EntityFramework.Tests
git commit -m "EntityUnitOfWork: no extra transaction, no execution strategy inside a user transaction, EF Core exceptions not wrapped"
```

---

### Task 3: Timestamps and soft delete

**Files:**
- Modify: `System.EntityFramework/DataContext.cs`
- Create: `System.EntityFramework/SoftDeleteQueryFilter.cs` (the public `SoftDeleteQueryFilter` class and the internal
  `SoftDeleteQueryFilterConvention`)
- Test: create `System.EntityFramework.Tests/SoftDeleteTests.cs`
- Test: modify `System.EntityFramework.Tests/PublicApi/Xpandables.EntityFramework.approved.txt`

**Interfaces:** Produces `public static class SoftDeleteQueryFilter { public const string Name = "Xpandables.SoftDelete"; }`
(namespace `Microsoft.EntityFramework`).

- [ ] **Step 1: Write the failing tests.**

```csharp
using Microsoft.Data.Sqlite;
using Microsoft.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

public sealed class SoftDeleteTests
{
	[Fact]
	public void Add_SetsCreatedOn()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ShopContext context = Shop.Create(connection);
		DateTime before = DateTime.UtcNow;
		Order order = new() { KeyId = 1, Name = "a", CreatedOn = DateTime.MinValue };

		context.Orders.Add(order);
		context.SaveChanges();

		Assert.True(order.CreatedOn >= before);
	}

	[Fact] // review: an untracked entity attached with Update() fired Tracked as Modified, never StateChanged: no stamp
	public void Update_UntrackedEntity_SetsUpdatedOn()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Update(new Order { KeyId = 1, Name = "b" });
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.NotNull(check.Orders.Single().UpdatedOn);
	}

	[Fact] // review focus 4: a stub removed without being loaded must not blank the row
	public void Remove_UntrackedEntity_KeepsTheRowAndItsColumns()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(new Order { KeyId = 1 });
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Order row = check.Orders.IgnoreQueryFilters().Single();
		Assert.True(row.IsDeleted);
		Assert.Equal("a", row.Name);
	}

	[Fact]
	public void Remove_TrackedEntity_IsHiddenFromQueries()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Single(order => order.KeyId == 1));
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(2, Assert.Single(check.Orders.ToList()).KeyId);
		Assert.Equal(2, check.Orders.IgnoreQueryFilters().Count());
		Assert.Equal(2, check.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).Count());
	}

	[Fact] // P1: a cascade applied at Remove() nulled the foreign keys of the dependents of an entity that stays
	public void Remove_KeepsTheForeignKeysOfItsDependents()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a", Notes = { new Note { Id = 1, Text = "n" } } });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Include(order => order.Notes).Single());
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(1, check.Notes.Single().OrderId);
	}

	[Fact] // review focus 2
	public void Remove_DerivedEntity_IsHiddenThroughTheRootFilter()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new SpecialOrder { KeyId = 1, Name = "a", Code = "x" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.OfType<SpecialOrder>().Single());
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Empty(check.Orders.OfType<SpecialOrder>());
		Assert.Single(check.Orders.IgnoreQueryFilters().OfType<SpecialOrder>());
	}

	[Fact] // review focus 1
	public void Stamps_AreSavedWithAutomaticChangeDetectionOff()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "b" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.ChangeTracker.AutoDetectChangesEnabled = false;
			Order updated = context.Orders.Single(order => order.KeyId == 1);
			updated.Name = "c";
			context.Entry(updated).State = EntityState.Modified;
			context.Orders.Remove(context.Orders.Single(order => order.KeyId == 2));
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Order[] rows = [.. check.Orders.IgnoreQueryFilters().OrderBy(order => order.KeyId)];
		Assert.NotNull(rows[0].UpdatedOn);
		Assert.True(rows[1].IsDeleted);
	}

	[Fact] // review focus 5
	public async Task SaveChangesAsync_StampsAsSaveChangesDoes()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		await using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(await context.Orders.SingleAsync());
			await context.SaveChangesAsync();
		}

		await using ShopContext check = Shop.Create(connection);
		Assert.Empty(await check.Orders.ToListAsync());
		Assert.True((await check.Orders.IgnoreQueryFilters().SingleAsync()).IsDeleted);
	}

	[Fact] // review focus 3: the documented hard delete
	public void ExecuteDelete_StillDeletesTheRow()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using ShopContext context = Shop.Create(connection);
		context.Orders.IgnoreQueryFilters().Where(order => order.KeyId == 1).ExecuteDelete();

		Assert.Empty(context.Orders.IgnoreQueryFilters());
	}

	[Fact] // the Dispose override unsubscribed the handlers, so a pooled context lost them on its next lease
	public void PooledContext_SecondLease_StillSoftDeletes()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = new ServiceCollection()
			.AddPooledDbContextFactory<ShopContext>(options => options.UseSqlite(connection))
			.BuildServiceProvider();
		IDbContextFactory<ShopContext> factory = provider.GetRequiredService<IDbContextFactory<ShopContext>>();

		using (ShopContext first = factory.CreateDbContext())
		{
			first.Database.EnsureCreated();
			first.Orders.Add(new Order { KeyId = 1, Name = "a", Notes = { new Note { Id = 1, Text = "n" } } });
			first.SaveChanges();
		}

		using (ShopContext second = factory.CreateDbContext())
		{
			second.Orders.Remove(second.Orders.Include(order => order.Notes).Single());
			second.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.True(check.Orders.IgnoreQueryFilters().Single().IsDeleted);
		Assert.Equal(1, check.Notes.Single().OrderId);
	}

	[Fact] // spec: an application's own named filter coexists with the soft-delete filter
	public void ANamedApplicationFilter_CoexistsWithTheSoftDeleteFilter()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "hidden" }, new Order { KeyId = 3, Name = "c" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Single(order => order.KeyId == 1));
			context.SaveChanges();
		}

		using NamedFilterContext check = Shop.Create(connection, options => new NamedFilterContext(options));
		Assert.Equal(3, Assert.Single(check.Orders.ToList()).KeyId);
		Assert.Equal(2, check.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).Count());
	}

	[Fact] // spec: an anonymous application filter coexists with the soft-delete filter (verify EF Core 10's rule)
	public void AnAnonymousApplicationFilter_CoexistsWithTheSoftDeleteFilter()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" }, new Order { KeyId = 2, Name = "hidden" }, new Order { KeyId = 3, Name = "c" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Single(order => order.KeyId == 1));
			context.SaveChanges();
		}

		using AnonymousFilterContext check = Shop.Create(connection, options => new AnonymousFilterContext(options));
		Assert.Equal(3, Assert.Single(check.Orders.ToList()).KeyId);
	}

	public sealed class NamedFilterContext(DbContextOptions options) : ShopContext(options)
	{
		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			base.OnModelCreating(modelBuilder);
			modelBuilder.Entity<Order>().HasQueryFilter("Visible", order => order.Name != "hidden");
		}
	}

	public sealed class AnonymousFilterContext(DbContextOptions options) : ShopContext(options)
	{
		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			base.OnModelCreating(modelBuilder);
			modelBuilder.Entity<Order>().HasQueryFilter(order => order.Name != "hidden");
		}
	}
}
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash $W/green.sh "FullyQualifiedName~SoftDeleteTests"
```

  Expected: build error CS0103/CS0246 (`SoftDeleteQueryFilter` does not exist).
  - Then stub `public static class SoftDeleteQueryFilter { public const string Name = "Xpandables.SoftDelete"; }`, with an
    XML summary, temporarily.
  - Expected after the stub: every soft-delete, cascade, pool and update test fails on its assertion. `Add_SetsCreatedOn`
    and `ExecuteDelete_StillDeletesTheRow` pass (pins).
  - Keep the stub: Step 3 completes it.
- [ ] **Step 3: Implement.** Write `System.EntityFramework/SoftDeleteQueryFilter.cs` (license header copied from
  `DataContext.cs`):

```csharp
using System.Linq.Expressions;

using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Microsoft.EntityFramework;

/// <summary>
/// The query filter <see cref="DataContext"/> puts on every <see cref="IEntity"/> type that maps a
/// <see cref="IEntity.DeletedOn"/> property: soft-deleted rows are hidden.
/// </summary>
/// <remarks>Show them with <c>IgnoreQueryFilters()</c>, or drop this filter only with
/// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c>.</remarks>
public static class SoftDeleteQueryFilter
{
	/// <summary>The name of the soft-delete query filter.</summary>
	public const string Name = "Xpandables.SoftDelete";
}

/// <summary>
/// Adds the soft-delete query filter, <c>DeletedOn == null</c>, to the root of every <see cref="IEntity"/> hierarchy that
/// maps <see cref="IEntity.DeletedOn"/>, once the model is complete (whatever order the application configured it in).
/// </summary>
internal sealed class SoftDeleteQueryFilterConvention : IModelFinalizingConvention
{
	public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
	{
		foreach (IConventionEntityType entityType in modelBuilder.Metadata.GetEntityTypes())
		{
			if (entityType.BaseType is not null
				|| entityType.IsOwned()
				|| !typeof(IEntity).IsAssignableFrom(entityType.ClrType)
				|| entityType.FindProperty(nameof(IEntity.DeletedOn))?.PropertyInfo is not { } deletedOn)
			{
				continue;
			}

			ParameterExpression entity = Expression.Parameter(entityType.ClrType, "entity");
			LambdaExpression filter = Expression.Lambda(
				Expression.Equal(Expression.Property(entity, deletedOn), Expression.Constant(null, typeof(DateTime?))),
				entity);

			entityType.Builder.HasQueryFilter(SoftDeleteQueryFilter.Name, filter);
		}
	}
}
```

  In `DataContext.cs`:
  - Delete `OnEntityTracked`, `OnEntityStateChanged` and the `Dispose` override.
  - The options constructor body becomes:

```csharp
	{
		// Soft delete turns a Deleted entry back into an update when saving: a cascade applied as soon as Remove() is
		// called (EF Core's default) would already have nulled the foreign keys of the dependents of an entity that stays.
		ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges;
	}
```

  - Add the members below, with `using Microsoft.EntityFrameworkCore.ChangeTracking;` kept and
    `using Microsoft.EntityFrameworkCore.Metadata.Conventions;` not needed:

```csharp
	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first (see <see cref="DataContext"/>).</remarks>
	public override int SaveChanges(bool acceptAllChangesOnSuccess)
	{
		StampEntities();
		return base.SaveChanges(acceptAllChangesOnSuccess);
	}

	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first (see <see cref="DataContext"/>).</remarks>
	public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
	{
		StampEntities();
		return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
	}

	/// <inheritdoc />
	/// <remarks>Adds the soft-delete query filter (<see cref="SoftDeleteQueryFilter"/>). An override must call this
	/// method.</remarks>
	protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
	{
		ArgumentNullException.ThrowIfNull(configurationBuilder);

		configurationBuilder.Conventions.Add(static _ => new SoftDeleteQueryFilterConvention());
		base.ConfigureConventions(configurationBuilder);
	}

	// ponytail: Entries() detects changes, then EF Core's save detects again; disabling detection around the base call
	// would break SavingChanges handlers that modify entities.
	private void StampEntities()
	{
		DateTime now = DateTime.UtcNow;

		foreach (EntityEntry<IEntity> entry in ChangeTracker.Entries<IEntity>())
		{
			switch (entry.State)
			{
				case EntityState.Added:
					entry.Entity.CreatedOn = now;
					break;
				case EntityState.Modified:
					entry.Entity.UpdatedOn = now;
					entry.DetectChanges();
					break;
				case EntityState.Deleted when entry.Metadata.FindProperty(nameof(IEntity.DeletedOn)) is not null:
					// Only DeletedOn is written: the other columns of a stub removed without being loaded are kept, and a
					// concurrency token is still checked against its original value.
					entry.State = EntityState.Unchanged;
					entry.Entity.DeletedOn = now;
					entry.Property(nameof(IEntity.DeletedOn)).IsModified = true;
					break;
			}
		}
	}
```

  - Rewrite the class `<remarks>`:

```csharp
/// <remarks>When saving, an added <see cref="IEntity"/> gets <see cref="IEntity.CreatedOn"/>, a modified one
/// <see cref="IEntity.UpdatedOn"/>, and a removed one whose type maps <see cref="IEntity.DeletedOn"/> is soft-deleted:
/// only its <see cref="IEntity.DeletedOn"/> is written, its dependents are untouched (the cascade timing is
/// <see cref="CascadeTiming.OnSaveChanges"/>), and the <see cref="SoftDeleteQueryFilter"/> hides it from queries.
/// Use <c>ExecuteDelete()</c> to delete rows.</remarks>
```

- [ ] **Step 4: Run the tests to verify they pass.**
  - Run the Step 2 command. Expected: PASS.
  - **If `AnAnonymousApplicationFilter…` fails because EF Core 10 refuses to combine anonymous and named filters:** record
    the exact exception as a ruling. Change the test to assert that the model build throws that exception, and say in
    the README that an application's filters on an `IEntity` type must be named. Ledger it.
  - **If `PooledContext_SecondLease…` fails because pooling resets `CascadeDeleteTiming`:** find out what EF Core resets
    (the systematic-debugging skill). Set the timing where a lease keeps it, and ledger it.
  - Then run the whole project. The snapshot fails: review the received diff. Expected:
    - `SoftDeleteQueryFilter` added;
    - the `SaveChanges(bool)`, `SaveChangesAsync(bool, …)` and `ConfigureConventions` overrides added;
    - `Dispose()` removed.

    Copy it over the approved file and rerun. Expected: all pass and 0 warnings.
- [ ] **Step 5: Commit.**

```bash
git add System.EntityFramework System.EntityFramework.Tests
git commit -m "DataContext: entities stamped at save time, soft delete with a named query filter, dependents untouched"
```

---

### Task 4: `GetRepository`, unit-of-work minors and docs

**Files:**
- Modify: `System.EntityFramework/EntityUnitOfWork.cs` (`GetRepository`, the factory cache, `ThrowIfDisposed`,
  `Dispose(bool)`, `DisposeAsync(bool)`, the CA2213 justification)
- Modify: `System.EntityFramework/IEntityUnitOfWork.cs` (constraint, docs), `System.EntityFramework/EntityRepository.cs`
  (remarks)
- Test: create `System.EntityFramework.Tests/RepositoryTests.cs`; update the approved snapshot

**Interfaces:** Consumes `Shop.Services(...)` (Task 1).

- [ ] **Step 1: Write the failing tests.**

```csharp
using Microsoft.Data.Sqlite;
using Microsoft.EntityFramework;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

public sealed class RepositoryTests
{
	[Fact]
	public void RegisteredInterface_IsResolvedAndReceivesTheContext()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection, configure: services =>
			services.AddXEntityRepository<IOrderRepository, OrderRepository>());
		using IServiceScope scope = provider.CreateScope();

		IOrderRepository repository = UnitOfWork(scope).GetRepository<IOrderRepository>();

		Assert.Same(scope.ServiceProvider.GetRequiredService<ShopContext>(), Assert.IsType<OrderRepository>(repository).Exposed);
	}

	[Fact] // review: a repository registered as a class was ignored and built anew
	public void RegisteredClass_IsTheRegisteredInstance()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection, configure: services => services.AddScoped<ContextRepository>());
		using IServiceScope scope = provider.CreateScope();

		Assert.Same(scope.ServiceProvider.GetRequiredService<ContextRepository>(), UnitOfWork(scope).GetRepository<ContextRepository>());
	}

	[Fact]
	public void UnregisteredClassWithAContextConstructor_IsBuiltWithTheContext()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();

		ContextRepository repository = UnitOfWork(scope).GetRepository<ContextRepository>();

		Assert.Same(scope.ServiceProvider.GetRequiredService<ShopContext>(), repository.Exposed);
	}

	[Fact] // review: ActivatorUtilities was handed a context that a parameterless constructor could not take
	public void UnregisteredClassWithAParameterlessConstructor_ReceivesTheContext()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();

		ReceiverRepository repository = UnitOfWork(scope).GetRepository<ReceiverRepository>();

		Assert.Same(scope.ServiceProvider.GetRequiredService<ShopContext>(), repository.Exposed);
	}

	[Fact] // review: the message pointed to a nonexistent "InjectAmbientContext"
	public void UnregisteredInterface_ThrowsAClearError()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => UnitOfWork(scope).GetRepository<IMissingRepository>());

		Assert.Contains("AddXEntityRepository", exception.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("InjectAmbientContext", exception.Message, StringComparison.Ordinal);
	}

	[Fact] // review: the disposed object was reported as the context
	public void DisposedUnitOfWork_NamesItself()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = UnitOfWork(scope);
		unitOfWork.Dispose();

		ObjectDisposedException exception = Assert.Throws<ObjectDisposedException>(() => unitOfWork.SaveChanges());

		Assert.Contains("EntityUnitOfWork", exception.ObjectName, StringComparison.Ordinal);
	}

	private static IEntityUnitOfWork<ShopContext> UnitOfWork(IServiceScope scope) =>
		scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();

	public interface IOrderRepository : IEntityRepository;

	public interface IMissingRepository : IEntityRepository;

	public sealed class OrderRepository(ShopContext context) : EntityRepository<ShopContext>(context), IOrderRepository
	{
		public ShopContext Exposed => Context;
	}

	public sealed class ContextRepository(ShopContext context) : EntityRepository<ShopContext>(context)
	{
		public ShopContext Exposed => Context;
	}

	public sealed class ReceiverRepository : EntityRepository<ShopContext>
	{
		public ShopContext Exposed => Context;
	}
}
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash $W/green.sh "FullyQualifiedName~RepositoryTests"
```

  Expected failures: `RegisteredClass…` (not the same instance), `…ParameterlessConstructor…` (InvalidOperationException),
  `UnregisteredInterface…` (message) and `DisposedUnitOfWork…` (ObjectName is the context). The other two pass (pins).
- [ ] **Step 3: Implement.** In `EntityUnitOfWork.cs`, the method `GetRepository` becomes:

```csharp
	/// <inheritdoc />
	/// <remarks>A registered repository (class or interface) is resolved from the container; an unregistered class is
	/// built with its dependencies from the container, given the unit of work's context when a constructor takes it.
	/// Either way, a repository that implements <see cref="IDataContextReceiver{TDataContext}"/> receives the unit of
	/// work's context.</remarks>
	/// <exception cref="InvalidOperationException">An interface or abstract repository type is not registered.</exception>
	public virtual TRepository GetRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TRepository>()
		where TRepository : class, IEntityRepository
	{
		ThrowIfDisposed();

		TRepository? repository = serviceProvider.GetService<TRepository>();
		if (repository is null)
		{
			if (typeof(TRepository).IsInterface || typeof(TRepository).IsAbstract)
			{
				throw new InvalidOperationException(
					$"No repository is registered for {typeof(TRepository).FullName}: register it with " +
					$"services.AddXEntityRepository<{typeof(TRepository).Name}, TImplementation>().");
			}

			repository = RepositoryFactory<TRepository>.Create(serviceProvider, _context);
		}

		if (repository is IDataContextReceiver<TContext> receiver)
		{
			receiver.Receive(_context);
		}

		return repository;
	}

	/// <summary>The constructor of an unregistered repository, looked up once per repository type: one that takes the
	/// context if there is one, otherwise one whose parameters all come from the container.</summary>
	private static class RepositoryFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRepository>
		where TRepository : class
	{
		private static readonly (ObjectFactory Factory, bool TakesContext) s_factory = CreateFactory();

		internal static TRepository Create(IServiceProvider services, TContext context) =>
			(TRepository)(s_factory.TakesContext
				? s_factory.Factory(services, [context])
				: s_factory.Factory(services, null));

		private static (ObjectFactory, bool) CreateFactory()
		{
			try
			{
				return (ActivatorUtilities.CreateFactory(typeof(TRepository), [typeof(TContext)]), true);
			}
			catch (InvalidOperationException)
			{
				// No constructor takes the context: it is received after construction (IDataContextReceiver).
				return (ActivatorUtilities.CreateFactory(typeof(TRepository), []), false);
			}
		}
	}
```

  Then, in the same file:
  - **CA2213:** `[SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The context is owned by the dependency injection container that created it.")]`.
  - **`ThrowIfDisposed`:** `private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);`
  - **`Dispose(bool)`:** the body becomes `IsDisposed = true;`. Keep the doc. Drop the comment-only `if` blocks, and
    replace them with `// The context belongs to the container that created it: it is not disposed here.`
  - **`DisposeAsync(bool)`:** becomes non-async:

```csharp
	protected virtual ValueTask DisposeAsync(bool disposing)
	{
		// The context belongs to the container that created it: it is not disposed here.
		IsDisposed = true;
		return ValueTask.CompletedTask;
	}
```

  In `IEntityUnitOfWork.cs`:
  - `public interface IEntityUnitOfWork<TContext> : IEntityUnitOfWork where TContext : DataContext;`
  - Fix the summary's `/// /// <para>` into `/// <para>`.
  - Every `<see cref="IDbTransaction"/>` becomes `<see cref="IDbContextTransaction"/>`. Remove `using System.Data;` if it
    becomes unused.
  - The `GetRepository` doc gains the same remark as the implementation, and
    `<exception cref="InvalidOperationException">An interface or abstract repository type is not registered.</exception>`.

  In `EntityRepository.cs`, replace the class remarks with:

```csharp
/// <remarks>A base for repositories over a <see cref="DataContext"/>: the context comes from the constructor, or from
/// the unit of work that creates or resolves the repository (<see cref="IDataContextReceiver{TDataContext}"/>).
/// <see cref="SaveChangesAsync"/> saves the context directly; save through <see cref="IEntityUnitOfWork"/> to use its
/// execution strategy.</remarks>
```

  Also delete the stray second `<remarks>Initializes a new instance…</remarks>` and the `<exception>` lines above the
  class.
- [ ] **Step 4: Run the tests to verify they pass.**
  - Run the Step 2 command, then the whole project.
  - The snapshot fails: review the received diff. Expected: the `IEntityUnitOfWork<TContext>` constraint and the
    non-async `DisposeAsync(bool)`. Copy it over the approved file and rerun.
  - Expected: all pass and 0 warnings.
- [ ] **Step 5: Commit.**

```bash
git add System.EntityFramework System.EntityFramework.Tests
git commit -m "GetRepository resolves registered repositories and builds the others with a cached factory; unit-of-work minors and docs"
```

---

### Task 5: Documentation and closing

**Files:** `System.EntityFramework/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, memory
`library-review-program.md`

- [ ] **Step 1: README.** Rewrite `System.EntityFramework/README.md`:
  - **Samples:** use `Entity<int>` with `KeyId`, a context `OrdersContext(DbContextOptions<OrdersContext> options) : DataContext(options)`
    and `services.AddXDataContext<OrdersContext>(…)`.
  - **Stamping:** `CreatedOn`, `UpdatedOn` and `DeletedOn` are set at save time.
  - **Soft delete:**
    - only `DeletedOn` is written;
    - the dependents are untouched (cascade timing `OnSaveChanges`);
    - `SoftDeleteQueryFilter.Name`, `IgnoreQueryFilters()` and `IgnoreQueryFilters([SoftDeleteQueryFilter.Name])`;
    - name your own filters (EF Core 10 named filters), or record the Task 3 ruling if anonymous filters are refused;
    - `ExecuteDelete()` for a hard delete;
    - a context overriding `ConfigureConventions` must call `base`;
    - a required dependent of a soft-deletable principal: EF Core warns that the filter hides the principal.
  - **Saving:**
    - through the execution strategy outside a transaction, as is inside one;
    - no extra transaction;
    - `DbUpdateException` / `DbUpdateConcurrencyException` unwrapped.
  - **`GetRepository` rules:** registered first; an unregistered class is built (with a context constructor, or
    parameterless with `IDataContextReceiver`); an unregistered interface throws.
  - **AOT:** not AOT-compatible, because EF Core is not; keep the existing explanation.
- [ ] **Step 2: BREAKING-CHANGES.md.** Add a section "Soft delete, saving and repositories (Xpandables.EntityFramework)"
  before "### No reflection; SQLite bare tables…", with one bullet each:
  - version 10.0.15 → 10.1.0;
  - `Remove()` soft-deletes an `IEntity` mapping `DeletedOn` (was a delete), and the named filter hides deleted rows;
  - the cascade timing becomes `OnSaveChanges`;
  - stamping at save time, and the `Dispose` override removed;
  - no extra transaction in `SaveChanges*`, and no execution strategy inside a user transaction;
  - EF Core exceptions are no longer wrapped in `InvalidOperationException`;
  - `IEntityUnitOfWork<TContext> where TContext : DataContext`;
  - `GetRepository` returns the registered instance of a registered class;
  - an unregistered interface throws a clear `InvalidOperationException`;
  - `DisposeAsync(bool)` is no longer `async`;
  - `ObjectDisposedException` names the unit of work.
- [ ] **Step 3: MIGRATION.md.** Add a section "## Migrating to Xpandables.EntityFramework 10.1.0" before "## Migrating to
  Xpandables.Data 10.1.0", with a `| Changed | Do instead |` table:
  - a hard delete expected from `Remove()` → `ExecuteDelete()`;
  - queries that should see deleted rows → `IgnoreQueryFilters([SoftDeleteQueryFilter.Name])`;
  - `catch (InvalidOperationException)` around `SaveChanges*` → catch `DbUpdateException` /
    `DbUpdateConcurrencyException`;
  - a context overriding `ConfigureConventions` → call `base.ConfigureConventions(configurationBuilder)`;
  - an unnamed `HasQueryFilter` on an `IEntity` type → name it (or the Task 3 ruling);
  - `IEntityUnitOfWork<TContext>` with a non-`DataContext` `TContext` → derive the context from `DataContext`.
- [ ] **Step 4: CHANGELOG.md.** Add "### Xpandables.EntityFramework — review" before "### Xpandables.AspNetCore.Net — A2…".
  Its **Fixed**, **Changed** and **Added** items mirror Steps 2 and 3, including the test project.
- [ ] **Step 5: Memory and green.**
  - Add a status line for the EntityFramework review to the memory `library-review-program.md`.
  - Run
    `LIBS="System.EntityFramework/System.EntityFramework.csproj" TESTS="System.EntityFramework.Tests/System.EntityFramework.Tests.csproj" bash $W/green.sh`.
    Expected: 0 warnings and all tests pass.
- [ ] **Step 6: Commit.**

```bash
git add System.EntityFramework BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md
git commit -m "Document the System.EntityFramework review"
```

---

## After the tasks

- Run one final whole-branch review on Opus, read-only. The reviewer must not run git stash, checkout, switch, reset,
  clean, restore, commit or add. Give it this plan's Review Focus and the ledger's `Ruling:` lines.
- Fix every finding test-first, minors included.
- Then present the finishing menu. The owner chooses the merge.
