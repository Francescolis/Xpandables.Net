using Microsoft.EntityFramework;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

/// <summary>An explicit registration replaces an earlier one; called twice, it registers once.</summary>
public sealed class EntityRegistrationTests
{
	[Fact]
	public void ExplicitRepository_TheLastCallWins()
	{
		var services = new ServiceCollection();
		services.AddXEntityRepository<RepositoryTests.IOrderRepository, RepositoryTests.OrderRepository>();
		services.AddXEntityRepository<RepositoryTests.IOrderRepository, OtherOrderRepository>();

		Assert.Equal(typeof(OtherOrderRepository), Assert.Single(services, descriptor => descriptor.ServiceType == typeof(RepositoryTests.IOrderRepository)).ImplementationType);
	}

	[Fact]
	public void UnitsOfWork_CalledTwice_RegisterOnce()
	{
		var services = new ServiceCollection();
		services.AddXEntityUnitOfWorkDefault<ShopContext>().AddXEntityUnitOfWorkDefault<ShopContext>();
		services.AddXEntityUnitOfWorkKeyed<EntityUnitOfWork<ShopContext>>("k").AddXEntityUnitOfWorkKeyed<EntityUnitOfWork<ShopContext>>("k");

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEntityUnitOfWork) && !descriptor.IsKeyedService);
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEntityUnitOfWork<ShopContext>));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEntityUnitOfWork) && Equals(descriptor.ServiceKey, "k"));
	}

	private sealed class OtherOrderRepository(ShopContext context) : EntityRepository<ShopContext>(context), RepositoryTests.IOrderRepository;
}
