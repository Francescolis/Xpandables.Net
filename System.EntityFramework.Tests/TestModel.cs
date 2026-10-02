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

/// <summary>A root that is not an <see cref="IEntity"/>: its hierarchy gets no soft-delete filter.</summary>
public class Document
{
	public int Id { get; set; }

	public string Title { get; set; } = string.Empty;
}

public sealed class SignedDocument : Document, IEntity
{
	object IEntity.KeyId => Id;

	public DateTime CreatedOn { get; set; }

	public DateTime? UpdatedOn { get; set; }

	public DateTime? DeletedOn { get; set; }

	public bool IsDeleted => DeletedOn.HasValue;
}

public class ShopContext(DbContextOptions options) : DataContext(options)
{
	public DbSet<Order> Orders => Set<Order>();

	public DbSet<Note> Notes => Set<Note>();

	public DbSet<Ticket> Tickets => Set<Ticket>();

	public DbSet<Document> Documents => Set<Document>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		base.OnModelCreating(modelBuilder);
		modelBuilder.Entity<SpecialOrder>();
		modelBuilder.Entity<SignedDocument>();
	}
}

public sealed class TransientTestException() : Exception("transient");

/// <summary>A retrying strategy (SQLite has none): retries <see cref="TransientTestException"/>.</summary>
public sealed class RetryingStrategy(ExecutionStrategyDependencies dependencies) : ExecutionStrategy(dependencies, 3, TimeSpan.Zero)
{
	protected override bool ShouldRetryOn(Exception exception) => exception is TransientTestException;
}

/// <summary>Fails the next commit once armed, as a transient fault at commit would (armed after the schema is created,
/// whose own commits the retrying strategy would otherwise absorb).</summary>
public sealed class FailFirstCommit : DbTransactionInterceptor
{
	private int _armed;

	public void Arm() => _armed = 1;

	public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result) =>
		Interlocked.Exchange(ref _armed, 0) == 1 ? throw new TransientTestException() : result;

	public override ValueTask<InterceptionResult> TransactionCommittingAsync(
		DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
		Interlocked.Exchange(ref _armed, 0) == 1 ? throw new TransientTestException() : ValueTask.FromResult(result);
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
