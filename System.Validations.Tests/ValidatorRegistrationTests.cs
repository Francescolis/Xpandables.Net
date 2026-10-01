namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

public sealed class ValidatorRegistrationTests
{
	[Fact]
	public void AddXValidator_TheProviderFindsTheValidatorByType()
	{
		// The endpoint validator only knows the argument's Type: the closed registration has to make that lookup work
		// without the assembly-scanning AddXValidators (not available under Native AOT).
		using ServiceProvider services = new ServiceCollection()
			.AddXValidatorFactory()
			.AddXValidatorProvider()
			.AddXValidator<RegisteredEntity, RegisteredEntityValidator>()
			.BuildServiceProvider();
		using IServiceScope scope = services.CreateScope();

		IValidator? validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(RegisteredEntity));

		Assert.IsType<RegisteredEntityValidator>(validator);
	}

	[Fact]
	public void AddXValidator_CalledTwice_RegistersOneResolver()
	{
		ServiceCollection services = new();

		services.AddXValidator<RegisteredEntity, RegisteredEntityValidator>();
		services.AddXValidator<RegisteredEntity, RegisteredEntityValidator>();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidatorResolver));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidator<RegisteredEntity>));
	}

	private sealed class RegisteredEntity : IRequiresValidation;

	private sealed class RegisteredEntityValidator : Validator<RegisteredEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(RegisteredEntity instance) => [];
	}
}
