namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

public sealed class ValidatorProviderTests
{
	[Fact]
	public void TryGetValidator_ByType_WithValidType_ReturnsValidator()
	{
		using ServiceProvider services = Build(withValidator: true);
		using IServiceScope scope = services.CreateScope();

		Assert.IsType<TestValidator>(Provider(scope).TryGetValidator(typeof(TestEntity)));
	}

	[Fact]
	public void TryGetValidator_ByType_WithNoValidator_ReturnsNull()
	{
		using ServiceProvider services = Build(withValidator: false);
		using IServiceScope scope = services.CreateScope();

		Assert.Null(Provider(scope).TryGetValidator(typeof(TestEntity)));
	}

	[Fact]
	public void TryGetValidator_ByType_WithNonIRequiresValidationType_ThrowsArgumentException()
	{
		using ServiceProvider services = Build(withValidator: false);
		using IServiceScope scope = services.CreateScope();

		Assert.Throws<ArgumentException>(() => Provider(scope).TryGetValidator(typeof(string)));
	}

	[Fact]
	public void TryGetValidator_ByType_WithNullType_ThrowsArgumentNullException()
	{
		using ServiceProvider services = Build(withValidator: false);
		using IServiceScope scope = services.CreateScope();

		Assert.Throws<ArgumentNullException>(() => Provider(scope).TryGetValidator(null!));
	}

	[Fact]
	public void TryGetValidator_Generic_WithValidator_ReturnsValidator()
	{
		using ServiceProvider services = Build(withValidator: true);
		using IServiceScope scope = services.CreateScope();

		Assert.IsType<TestValidator>(Provider(scope).TryGetValidator<TestEntity>());
	}

	[Fact]
	public void TryGetValidator_Generic_WithNoValidator_ReturnsNull()
	{
		using ServiceProvider services = Build(withValidator: false);
		using IServiceScope scope = services.CreateScope();

		Assert.Null(Provider(scope).TryGetValidator<TestEntity>());
	}

	private static ServiceProvider Build(bool withValidator)
	{
		ServiceCollection services = new();
		_ = withValidator ? services.AddXValidator<TestEntity, TestValidator>() : services.AddXValidatorProvider();
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	private static IValidatorProvider Provider(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

	public sealed record TestEntity : IRequiresValidation
	{
		public string Name { get; init; } = string.Empty;
	}

	public sealed class TestValidator : Validator<TestEntity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) => [];
	}
}
