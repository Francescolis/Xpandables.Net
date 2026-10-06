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

	[Fact]
	public void Stamps_ComeFromTheContextsTimeProvider()
	{
		var clock = new FixedClock(new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero));
		using SqliteConnection connection = Shop.OpenConnection();
		using ClockedContext context = Shop.Create(connection, options => new ClockedContext(options, clock));
		Ticket ticket = new() { KeyId = 1 };

		context.Tickets.Add(ticket);
		context.SaveChanges();
		context.Entry(ticket).State = EntityState.Modified;
		context.SaveChanges();
		context.Tickets.Remove(ticket);
		context.SaveChanges();

		DateTime now = clock.GetUtcNow().UtcDateTime;
		Assert.Equal((now, now, now), (ticket.CreatedOn, ticket.UpdatedOn, ticket.DeletedOn));
	}

	private sealed class FixedClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	private sealed class ClockedContext(DbContextOptions options, TimeProvider clock) : DataContext(options, clock)
	{
		public DbSet<Ticket> Tickets => Set<Ticket>();
	}

	[Fact] // an untracked entity attached with Update() is stamped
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

	[Fact] // a stub removed without being loaded does not blank the row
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

	[Fact] // a cascade applied at Remove() would null the foreign keys of the dependents of an entity that stays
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

	[Fact]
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

	[Fact]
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

	[Fact]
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

	[Fact] // the documented hard delete
	public void ExecuteDelete_StillDeletesTheRow()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using ShopContext context = Shop.Create(connection);
		context.Orders.IgnoreQueryFilters().Where(order => order.KeyId == 1).ExecuteDelete();

		Assert.Empty(context.Orders.IgnoreQueryFilters());
	}

	[Fact] // the documented purge bypasses the filter, or it would delete nothing once the row is soft-deleted
	public void ExecuteDelete_WithoutTheSoftDeleteFilter_PurgesASoftDeletedRow()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using ShopContext context = Shop.Create(connection);
		context.Orders.Remove(context.Orders.Single());
		context.SaveChanges();

		Assert.Equal(0, context.Orders.Where(order => order.KeyId == 1).ExecuteDelete());
		Assert.Equal(1, context.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).Where(order => order.KeyId == 1).ExecuteDelete());
		Assert.Empty(context.Orders.IgnoreQueryFilters());
	}

	[Fact] // Find and Local do not return it
	public void SoftDeletedEntity_IsDetachedAfterTheSave()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a", Notes = { new Note { Id = 1, Text = "n" } } });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Include(order => order.Notes).Single());
			context.SaveChanges();

			Assert.Empty(context.Orders.Local);
			Assert.Null(context.Orders.Find(1));
			context.Notes.Local.Single().Text = "m";
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(1, check.Notes.Single().OrderId);
	}

	[Fact] // a type the filter does not hide would reappear in queries if soft-deleted
	public void Remove_EntityWithoutTheFilter_IsDeleted()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new SignedDocument { Id = 1, Title = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Documents.Remove(context.Documents.Single());
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Empty(check.Documents.IgnoreQueryFilters());
	}

	[Fact] // with detection off, only the stamp is added to a partial change
	public void PartialChange_WithDetectionOff_IsStamped()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.ChangeTracker.AutoDetectChangesEnabled = false;
			Order order = context.Orders.Single();
			order.Name = "c";
			context.Entry(order).Property(entity => entity.Name).IsModified = true;
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Order row = check.Orders.Single();
		Assert.Equal("c", row.Name);
		Assert.NotNull(row.UpdatedOn);
	}

	[Fact]
	public void TrackedChange_SetsUpdatedOn()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Single().Name = "b";
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.NotNull(check.Orders.Single().UpdatedOn);
	}

	[Fact] // a soft delete is not an update
	public void Remove_LeavesUpdatedOnNull()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });

		using (ShopContext context = Shop.Create(connection))
		{
			context.Orders.Remove(context.Orders.Single());
			context.SaveChanges();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Null(check.Orders.IgnoreQueryFilters().Single().UpdatedOn);
	}

	[Fact] // the concurrency token is still checked by a soft delete
	public void Remove_WithAStaleConcurrencyToken_Throws()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Ticket { KeyId = 1, Title = "a", Version = 1 });

		using ShopContext context = Shop.Create(connection);
		Ticket ticket = context.Tickets.Single();
		context.Database.ExecuteSql($"UPDATE Tickets SET Version = 5");
		context.Tickets.Remove(ticket);

		Assert.Throws<DbUpdateConcurrencyException>(() => context.SaveChanges());
	}

	[Fact] // a pooled context keeps soft-deleting on its next lease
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

	[Fact] // an application's own named filter coexists with the soft-delete filter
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

	[Fact] // EF Core 10 cannot combine an anonymous filter with named ones: the model build says which type and what to do
	public void AnAnonymousApplicationFilter_IsReportedWithTheFix()
	{
		using SqliteConnection connection = Shop.OpenConnection();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			Shop.Create(connection, options => new AnonymousFilterContext(options)));

		Assert.Contains("Order", exception.Message, StringComparison.Ordinal);
		Assert.Contains(SoftDeleteQueryFilter.Name, exception.Message, StringComparison.Ordinal);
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
