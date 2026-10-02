using System.Reflection;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFramework;
using Microsoft.Extensions.DependencyInjection;

namespace System.EntityFramework.Tests;

public sealed class EntityEdgeCaseTests
{
	[Fact] // each overload needs a registration or an assembly: a call with neither is not ambiguous, it does not compile
	public void AddXEntityRepositories_EveryOverloadRequiresAnArgument()
	{
		MethodInfo[] overloads = [.. typeof(ServiceCollectionExtensions).GetMethods()
			.Where(method => method.Name == nameof(ServiceCollectionExtensions.AddXEntityRepositories))];

		Assert.Equal(2, overloads.Length);
		Assert.All(overloads, method =>
		{
			ParameterInfo first = method.GetParameters()[2];
			Assert.False(first.IsDefined(typeof(ParamArrayAttribute)));
			Assert.False(first.IsDefined(typeof(System.Runtime.CompilerServices.ParamCollectionAttribute)));
		});
	}

	[Fact]
	public void AddXEntityRepositories_ScansTheGivenAssembly()
	{
		var services = new ServiceCollection();

		services.AddXEntityRepositories(ServiceLifetime.Scoped, typeof(RepositoryTests.OrderRepository).Assembly);

		Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(RepositoryTests.IOrderRepository));
	}

	[Fact]
	public void UnitOfWork_NullServiceProvider_Throws()
	{
		using SqliteConnection connection = Shop.OpenConnection();
		using ShopContext context = Shop.Create(connection);

		Assert.Throws<ArgumentNullException>(() => new EntityUnitOfWork<ShopContext>(context, null!));
	}
}
