using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>Every validator runs on both lookups; a type without validator fails loudly; the defaults keep the
/// application's registrations (archive 808dba44, adapted to the generated registration).</summary>
public sealed class ValidationCorrectnessTests
{
	[Fact]
	public async Task Provider_WithTwoValidators_RunsBoth()
	{
		using ServiceProvider provider = Build(services => services
			.AddXValidator<OrderCommand, NameRule>()
			.AddXValidator<OrderCommand, QuantityRule>());
		using IServiceScope scope = provider.CreateScope();

		IValidator validator = Assert.IsAssignableFrom<IValidator>(
			scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(OrderCommand)));
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(new OrderCommand(null, -1));

		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Name)));
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Quantity)));
	}

	[Fact]
	public void GenericLookup_AndLookupByType_Agree()
	{
		using ServiceProvider provider = Build(services => services
			.AddXValidator<OrderCommand, NameRule>()
			.AddXValidator<OrderCommand, QuantityRule>());
		using IServiceScope scope = provider.CreateScope();
		IValidatorProvider validators = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

		Assert.Equal(2, validators.TryGetValidator<OrderCommand>()!.Validate(new OrderCommand(null, -1)).Count);
		Assert.Equal(2, validators.TryGetValidator(typeof(OrderCommand))!.Validate(new OrderCommand(null, -1)).Count);
	}

	[Fact] // final review: the generic lookup found a plain IValidator<T> registration the lookup by type did not
	public void PlainRegistration_IsFoundByNeitherLookup()
	{
		using ServiceProvider provider = Build(services => services
			.AddXValidatorProvider()
			.AddTransient<IValidator<OrderCommand>, NameRule>());
		using IServiceScope scope = provider.CreateScope();
		IValidatorProvider validators = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

		Assert.Null(validators.TryGetValidator(typeof(OrderCommand)));
		Assert.Null(validators.TryGetValidator<OrderCommand>());
	}

	[Fact]
	public async Task CompositeValidator_WithoutAnyValidator_FailsLoudly()
	{
		CompositeValidator<OrderCommand> composite = new([]);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => composite.ValidateAsync(new OrderCommand("a", 1)).AsTask());

		Assert.Contains(nameof(OrderCommand), exception.Message, StringComparison.Ordinal);
		Assert.Contains("AddXValidator<OrderCommand, OrderCommandValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void CompositeValidator_NullInstance_ThrowsArgumentNullException()
	{
		CompositeValidator<OrderCommand> composite = new([new NameRule()]);

		Assert.Throws<ArgumentNullException>(() => composite.Validate(null!));
	}

	[Fact]
	public void GetRequiredValidator_WithoutValidator_NamesTheRegistration()
	{
		using ServiceProvider provider = Build(services => services.AddXValidatorProvider());
		using IServiceScope scope = provider.CreateScope();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(OrderCommand)));

		Assert.Contains("AddXValidator<OrderCommand, OrderCommandValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void DefaultRegistrations_KeepTheApplicationsProvider()
	{
		ServiceCollection services = new();
		services.AddScoped<IValidatorProvider, CustomProvider>();

		services.AddXValidatorProvider().AddXValidator<OrderCommand, NameRule>();

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
	}

	[Fact]
	public void ExplicitRegistration_ReplacesTheDefault()
	{
		ServiceCollection services = new();
		services.AddXValidatorProvider();

		services.AddXValidatorProvider<CustomProvider>();

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
	}

	private static ServiceProvider Build(Action<IServiceCollection> configure)
	{
		ServiceCollection services = new();
		configure(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	public sealed record OrderCommand(string? Name, int Quantity) : IRequiresValidation;

	internal sealed class NameRule : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", [nameof(OrderCommand.Name)])] : [];
	}

	internal sealed class QuantityRule : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			instance.Quantity > 0 ? [] : [new ValidationResult("Quantity must be positive.", [nameof(OrderCommand.Quantity)])];
	}

	internal sealed class CustomProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}
}
