namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;

public sealed class ValidatorFactoryTests
{
    [Fact]
    public void CreateValidator_ByType_WithResolver_ReturnsValidator()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, TestValidator>();
        using ServiceProvider provider = services.BuildServiceProvider();

        var resolvers = new IValidatorResolver[] { new ValidatorResolver<TestEntity>() };
        var factory = new ValidatorFactory(provider, resolvers);
		IValidator? result = factory.CreateValidator(typeof(TestEntity));

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void CreateValidator_ByType_WithNoMatchingResolver_ReturnsNull()
    {
        var services = new ServiceCollection();
        using ServiceProvider provider = services.BuildServiceProvider();

        var factory = new ValidatorFactory(provider, []);
		IValidator? result = factory.CreateValidator(typeof(TestEntity));

        Assert.Null(result);
    }

    [Fact]
    public void CreateValidator_ByType_WithNullType_ThrowsArgumentNullException()
    {
        var services = new ServiceCollection();
        using ServiceProvider provider = services.BuildServiceProvider();

        var factory = new ValidatorFactory(provider, []);

        Assert.Throws<ArgumentNullException>(() => factory.CreateValidator(null!));
    }

    [Fact]
    public void CreateValidator_Generic_WithRegisteredValidator_ReturnsValidator()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, TestValidator>();
        using ServiceProvider provider = services.BuildServiceProvider();

        var factory = new ValidatorFactory(provider, []);
		IValidator<TestEntity>? result = ((IValidatorFactory)factory).CreateValidator<TestEntity>();

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void CreateValidator_Generic_WithNoRegistration_ReturnsNull()
    {
        var services = new ServiceCollection();
        using ServiceProvider provider = services.BuildServiceProvider();

        var factory = new ValidatorFactory(provider, []);
		IValidator<TestEntity>? result = ((IValidatorFactory)factory).CreateValidator<TestEntity>();

        Assert.Null(result);
    }

    [Fact]
    public void CreateValidator_ByType_WithResolverReturningNull_ReturnsNull()
    {
        var services = new ServiceCollection();
        using ServiceProvider provider = services.BuildServiceProvider();

        var resolvers = new IValidatorResolver[] { new NullResolver<TestEntity>() };
        var factory = new ValidatorFactory(provider, resolvers);
		IValidator? result = factory.CreateValidator(typeof(TestEntity));

        Assert.Null(result);
    }

    private sealed record TestEntity : IRequiresValidation
    {
        public string Name { get; init; } = string.Empty;
    }

    private sealed class TestValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    private sealed class NullResolver<TArgument> : IValidatorResolver<TArgument>
        where TArgument : class, IRequiresValidation
    {
        public Type TargetType => typeof(TArgument);

        public IValidator? Resolve(IServiceProvider serviceProvider) => null;
    }
}
