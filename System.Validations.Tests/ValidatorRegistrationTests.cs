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
						.AddXValidatorProvider()
			.AddXValidator<RegisteredEntity, RegisteredEntityValidator>()
			.BuildServiceProvider();
		using IServiceScope scope = services.CreateScope();

		IValidator? validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(RegisteredEntity));

		Assert.IsType<RegisteredEntityValidator>(validator);
	}

	[Fact]
	public void AddXValidator_AValidatorWithAScopedDependency_IsResolvedFromTheRequestScope()
	{
		// The factory resolves validators from the provider it was created by: a singleton factory captured the root
		// provider, which refuses a scoped dependency (ValidateScopes) or keeps it alive across requests.
		ServiceCollection services = new();
		services.AddScoped<ScopedDependency>();
		services.AddXValidator<RegisteredEntity, ScopedEntityValidator>();
		using ServiceProvider root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		using IServiceScope first = root.CreateScope();
		using IServiceScope second = root.CreateScope();

		var a = (ScopedEntityValidator?)first.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(RegisteredEntity));
		var b = (ScopedEntityValidator?)second.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(RegisteredEntity));

		Assert.NotNull(a);
		Assert.NotNull(b);
		Assert.NotSame(a.Dependency, b.Dependency);
	}

	[Fact]
	public void TryGetValidatorGeneric_WithTwoValidators_RunsBoth()
	{
		using ServiceProvider services = new ServiceCollection()
						.AddXValidatorProvider()
			.AddXValidator<RegisteredEntity, FirstFailingValidator>()
			.AddXValidator<RegisteredEntity, SecondFailingValidator>()
			.BuildServiceProvider();
		using IServiceScope scope = services.CreateScope();

		IValidator? validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator<RegisteredEntity>();

		Assert.Equal(2, Assert.IsAssignableFrom<IValidator<RegisteredEntity>>(validator).Validate(new RegisteredEntity()).Count);
	}

	[Fact]
	public void AddXValidator_CalledTwice_RegistersOneResolver()
	{
		ServiceCollection services = new();

		services.AddXValidator<RegisteredEntity, RegisteredEntityValidator>();
		services.AddXValidator<RegisteredEntity, RegisteredEntityValidator>();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidatorResolver));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidator<RegisteredEntity>));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ICompositeValidator<RegisteredEntity>));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidatorProvider));
	}

	internal sealed class RegisteredEntity : IRequiresValidation;

	internal sealed class RegisteredEntityValidator : Validator<RegisteredEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(RegisteredEntity instance) => [];
	}

	internal sealed class ScopedDependency;

	internal sealed class ScopedEntityValidator(ScopedDependency dependency) : Validator<RegisteredEntity>
	{
		public ScopedDependency Dependency => dependency;

		public override IReadOnlyCollection<ValidationResult> Validate(RegisteredEntity instance) => [];
	}

	internal sealed class FirstFailingValidator : Validator<RegisteredEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(RegisteredEntity instance) => [new ValidationResult("first")];
	}

	internal sealed class SecondFailingValidator : Validator<RegisteredEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(RegisteredEntity instance) => [new ValidationResult("second")];
	}
}
