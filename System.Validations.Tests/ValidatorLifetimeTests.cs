using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>A validator's lifetime can be chosen; an earlier registration of the pair is kept.</summary>
public sealed class ValidatorLifetimeTests
{
	[Fact]
	public void Validator_TakesALifetime()
	{
		var services = new ServiceCollection();
		services.AddXValidator<CompositeValidatorTests.TestEntity, CompositeValidatorTests.PassValidator>(ServiceLifetime.Scoped);
		services.AddXValidator<CompositeValidatorTests.TestEntity, CompositeValidatorTests.PassValidator>();

		Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidator<CompositeValidatorTests.TestEntity>)).Lifetime);
	}
}
