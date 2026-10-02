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

	[Fact] // final review: an unbuildable repository surfaced as a TypeInitializationException hiding its cause
	public void UnregisteredClassWithAmbiguousConstructors_ThrowsAClearError()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ServiceProvider provider = Shop.Services(connection);
		using IServiceScope scope = provider.CreateScope();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => UnitOfWork(scope).GetRepository<AmbiguousRepository>());

		Assert.Contains(nameof(AmbiguousRepository), exception.Message, StringComparison.Ordinal);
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

	public sealed class AmbiguousRepository : EntityRepository<ShopContext>
	{
		public AmbiguousRepository(IServiceProvider services) => ArgumentNullException.ThrowIfNull(services);

		public AmbiguousRepository(TimeProvider clock) => ArgumentNullException.ThrowIfNull(clock);
	}

	public sealed class ReceiverRepository : EntityRepository<ShopContext>
	{
		public ShopContext Exposed => Context;
	}
}
