namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Defects of the validators fixed in 10.1.0: the endpoint path running only one validator, a type to validate
/// without any validator passing silently, the default registrations replacing the application's, open generic
/// argument types breaking the scan, and specifications compiled on every evaluation.
/// </summary>
public sealed class ValidationCorrectnessTests
{
	[Fact]
	public void CombiningSpecifications_WithANullOperand_ThrowsArgumentNullException()
	{
		Specification<string> some = new(value => value.Length > 0);

		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, some, System.Linq.Expressions.ExpressionType.AndAlso)).ParamName);
		Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => new Specification<string>(some, (ISpecification<string>)null!, System.Linq.Expressions.ExpressionType.AndAlso)).ParamName);
		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, value => true, System.Linq.Expressions.ExpressionType.OrElse)).ParamName);
	}

	[Fact]
	public async Task Provider_WithDataAnnotationsAndACustomValidator_RunsBoth()
	{
		using ServiceProvider provider = BuildProvider();
		using IServiceScope scope = provider.CreateScope();

		IValidator validator = Assert.IsAssignableFrom<IValidator>(
			scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(OrderCommand)));

		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(new OrderCommand(null, -1));

		// [Required] from DataAnnotations and the custom rule: the endpoint path used to keep only the custom one.
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Name)));
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Quantity)));
	}

	[Fact]
	public async Task Factory_TypedValidator_RunsEveryValidator()
	{
		using ServiceProvider provider = BuildProvider();
		using IServiceScope scope = provider.CreateScope();

		IValidator<OrderCommand> validator = Assert.IsAssignableFrom<IValidator<OrderCommand>>(
			scope.ServiceProvider.GetRequiredService<IValidatorFactory>().CreateValidator<OrderCommand>());

		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(new OrderCommand(null, -1));

		Assert.Equal(2, results.Count);
	}

	[Fact]
	public void Resolver_WithSeveralCustomValidators_ReturnsThemAll()
	{
		ServiceCollection services = new();
		services.AddTransient<IValidator<OrderCommand>, QuantityValidator>();
		services.AddTransient<IValidator<OrderCommand>, NameLengthValidator>();
		using ServiceProvider provider = services.BuildServiceProvider();

		IValidator validator = Assert.IsAssignableFrom<IValidator>(new ValidatorResolver<OrderCommand>().Resolve(provider));

		Assert.Equal(2, validator.Validate(new OrderCommand("too-long-name", -1)).Count);
	}

	[Fact]
	public async Task CompositeValidator_WithoutAnyValidator_FailsLoudly()
	{
		CompositeValidator<OrderCommand> composite = new([]);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			async () => await composite.ValidateAsync(new OrderCommand("a", 1)));

		Assert.Contains(nameof(OrderCommand), exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void DefaultRegistrations_KeepTheApplicationsProviderAndFactory()
	{
		ServiceCollection services = new();
		services.AddScoped<IValidatorProvider, CustomProvider>();
		services.AddScoped<IValidatorFactory, CustomFactory>();

		services.AddXValidatorProvider();
		services.AddXValidatorFactory();
		services.AddXValidators(typeof(ValidationCorrectnessTests).Assembly);

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
		Assert.Equal(typeof(CustomFactory), Assert.Single(services, d => d.ServiceType == typeof(IValidatorFactory)).ImplementationType);
	}

	[Fact]
	public void ExplicitRegistrations_ReplaceTheDefaults()
	{
		ServiceCollection services = new();
		services.AddXValidatorProvider();

		services.AddXValidatorProvider<CustomProvider>();

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
	}

	[Fact]
	public void AddXValidators_WithAnOpenGenericArgumentType_BuildsAWorkingContainer()
	{
		ServiceCollection services = new();
		services.AddXValidators(typeof(GenericCommand<>).Assembly);
		using ServiceProvider provider = services.BuildServiceProvider();

		IValidatorResolver[] resolvers = [.. provider.GetServices<IValidatorResolver>()];

		Assert.DoesNotContain(resolvers, r => r.TargetType.ContainsGenericParameters);
		Assert.Contains(resolvers, r => r.TargetType == typeof(OrderCommand));
	}

	[Fact]
	public void Specification_IsCompiledOnce()
	{
		Specification<OrderCommand> specification = new(command => command.Quantity > 0);

		Func<OrderCommand, bool> first = specification;
		Func<OrderCommand, bool> second = specification;

		Assert.Same(first, second);
		Assert.True(specification.IsSatisfiedBy(new OrderCommand("a", 1)));
		Assert.False(specification.IsSatisfiedBy(new OrderCommand("a", 0)));
	}

	private static ServiceProvider BuildProvider()
	{
		ServiceCollection services = new();
		services.AddXValidatorFactory();
		services.AddXValidatorProvider();
		services.TryAddEnumerable(ServiceDescriptor.Transient(typeof(IValidator<>), typeof(DefaultValidator<>)));
		services.AddTransient<IValidator<OrderCommand>, QuantityValidator>();
		services.AddSingleton<IValidatorResolver, ValidatorResolver<OrderCommand>>();

		return services.BuildServiceProvider();
	}

	public sealed record OrderCommand([property: Required] string? Name, int Quantity) : IRequiresValidation;

	public sealed record GenericCommand<T>(T Value) : IRequiresValidation;

	public sealed class QuantityValidator : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			instance.Quantity > 0 ? [] : [new ValidationResult("Quantity must be positive.", [nameof(OrderCommand.Quantity)])];
	}

	public sealed class NameLengthValidator : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			instance.Name is { Length: > 5 } ? [new ValidationResult("Name is too long.", [nameof(OrderCommand.Name)])] : [];
	}

	private sealed class CustomProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}

	private sealed class CustomFactory : IValidatorFactory
	{
		public IValidator? CreateValidator(Type type) => null;

		public IValidator<TArgument>? CreateValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}
}
