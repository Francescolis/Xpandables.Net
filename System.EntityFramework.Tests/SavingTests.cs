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

	[Fact] // inside the caller's transaction the save joins it: rolling the transaction back undoes the save
	public async Task SaveChangesAsync_InsideAUserTransaction_JoinsIt()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		ShopContext context = scope.ServiceProvider.GetRequiredService<ShopContext>();

		await using (IDbContextTransaction transaction = await unitOfWork.BeginTransactionAsync())
		{
			context.Orders.Add(new Order { KeyId = 1, Name = "a" });
			Assert.Equal(1, await unitOfWork.SaveChangesAsync());
			await transaction.RollbackAsync();
		}

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(0, await check.Orders.CountAsync());
	}

	[Fact] // EF Core's rule (README): with a retrying strategy, a user transaction runs inside the strategy as a whole
	public async Task SaveChangesAsync_UserTransactionInsideARetryingStrategy_Saves()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection, sqlite => sqlite.ExecutionStrategy(dependencies => new RetryingStrategy(dependencies)));
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		ShopContext context = scope.ServiceProvider.GetRequiredService<ShopContext>();

		await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
		{
			await using IDbContextTransaction transaction = await unitOfWork.BeginTransactionAsync();
			context.Orders.Add(new Order { KeyId = 1, Name = "a" });
			await unitOfWork.SaveChangesAsync();
			await transaction.CommitAsync();
		});

		Assert.Equal(1, await context.Orders.CountAsync());
	}

	[Fact]
	public async Task SaveChangesAsync_RetriedAfterAFailedCommit_SavesTheChanges()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		FailFirstCommit failFirstCommit = new();
		using ServiceProvider provider = Shop.Services(
			connection,
			sqlite => sqlite.ExecutionStrategy(dependencies => new RetryingStrategy(dependencies)),
			[failFirstCommit]);
		failFirstCommit.Arm();
		using IServiceScope scope = provider.CreateScope();
		IEntityUnitOfWork<ShopContext> unitOfWork = scope.ServiceProvider.GetRequiredService<IEntityUnitOfWork<ShopContext>>();
		scope.ServiceProvider.GetRequiredService<ShopContext>().Orders.Add(new Order { KeyId = 1, Name = "a" });

		await unitOfWork.SaveChangesAsync();

		using ShopContext check = Shop.Create(connection);
		Assert.Equal(1, await check.Orders.CountAsync());
	}

	[Fact]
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

	[Fact]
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

	[Fact] // Update() of a disconnected entity marks CreatedOn modified; the stored creation time is kept
	public async Task Update_OfADisconnectedEntity_KeepsTheStoredCreatedOn()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });
		DateTime created;
		using (ShopContext read = Shop.Create(connection))
		{
			created = (await read.Orders.SingleAsync()).CreatedOn;
		}

		using (ShopContext context = Shop.Create(connection))
		{
			context.Update(new Order { KeyId = 1, Name = "b" });
			await context.SaveChangesAsync();
		}

		using ShopContext check = Shop.Create(connection);
		Order order = await check.Orders.SingleAsync();
		Assert.NotEqual(default, created);
		Assert.Equal(("b", created), (order.Name, order.CreatedOn));
		Assert.NotNull(order.UpdatedOn);
	}

	[Fact] // a soft delete (DeletedOn set on a loaded entity) is not an update: CreatedOn is kept and UpdatedOn stays null
	public async Task Save_OfASoftDeletingEntity_KeepsCreatedOnAndLeavesUpdatedOnNull()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		Shop.Seed(connection, new Order { KeyId = 1, Name = "a" });
		DateTime created;
		using (ShopContext read = Shop.Create(connection))
		{
			created = (await read.Orders.SingleAsync()).CreatedOn;
		}

		using (ShopContext context = Shop.Create(connection))
		{
			(await context.Orders.SingleAsync()).DeletedOn = DateTime.UtcNow;
			await context.SaveChangesAsync();
		}

		using ShopContext check = Shop.Create(connection);
		Order order = await check.Orders.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).SingleAsync();
		Assert.Equal((created, null), (order.CreatedOn, order.UpdatedOn));
		Assert.NotNull(order.DeletedOn);
	}

	[Fact] // a model without a CreatedOn property: the Modified stamp does not look for it
	public async Task Save_OfAModifiedEntityWithoutACreatedOnProperty_Succeeds()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using (ShopContext seed = Shop.Create(connection, options => new NoCreatedOnContext(options)))
		{
			seed.Orders.Add(new Order { KeyId = 1, Name = "a" });
			await seed.SaveChangesAsync();
		}

		using (ShopContext context = Shop.Create(connection, options => new NoCreatedOnContext(options)))
		{
			Order order = await context.Orders.SingleAsync();
			order.Name = "b";
			await context.SaveChangesAsync();
		}

		using ShopContext check = Shop.Create(connection, options => new NoCreatedOnContext(options));
		Order saved = await check.Orders.SingleAsync();
		Assert.Equal("b", saved.Name);
		Assert.NotNull(saved.UpdatedOn);
	}

	private sealed class NoCreatedOnContext(DbContextOptions options) : ShopContext(options)
	{
		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			base.OnModelCreating(modelBuilder);
			modelBuilder.Entity<Order>().Ignore(order => order.CreatedOn);
		}
	}
}
