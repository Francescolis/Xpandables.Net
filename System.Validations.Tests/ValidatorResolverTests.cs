namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;

public sealed class ValidatorResolverTests
{
    [Fact]
    public void Resolve_WithRegisteredValidator_ReturnsValidator()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, TestValidator>();
        using ServiceProvider provider = services.BuildServiceProvider();
        var resolver = new ValidatorResolver<TestEntity>();
		IValidator? result = resolver.Resolve(provider);

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void Resolve_WithNoValidators_ReturnsNull()
    {
        var services = new ServiceCollection();
        using ServiceProvider provider = services.BuildServiceProvider();
        var resolver = new ValidatorResolver<TestEntity>();
		IValidator? result = resolver.Resolve(provider);

        Assert.Null(result);
    }

    [Fact]
    public void Resolve_WithOnlyDefaultValidator_ReturnsDefaultValidator()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, DefaultValidator<TestEntity>>();
        using ServiceProvider provider = services.BuildServiceProvider();
        var resolver = new ValidatorResolver<TestEntity>();
		IValidator? result = resolver.Resolve(provider);

        Assert.IsType<DefaultValidator<TestEntity>>(result);
    }

    [Fact]
    public void Resolve_WithDefaultAndSpecific_FiltersDefault()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, DefaultValidator<TestEntity>>();
        services.AddTransient<IValidator<TestEntity>, TestValidator>();
        using ServiceProvider provider = services.BuildServiceProvider();
        var resolver = new ValidatorResolver<TestEntity>();
		IValidator? result = resolver.Resolve(provider);

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void Resolve_WithMultipleSpecific_RunsEveryValidator()
    {
        var services = new ServiceCollection();
        services.AddTransient<IValidator<TestEntity>, FailingValidator>();
        services.AddTransient<IValidator<TestEntity>, AnotherFailingValidator>();
        using ServiceProvider provider = services.BuildServiceProvider();
        var resolver = new ValidatorResolver<TestEntity>();

        IValidator<TestEntity> result = Assert.IsAssignableFrom<IValidator<TestEntity>>(resolver.Resolve(provider));

        Assert.Equal(["first", "second"], result.Validate(new TestEntity()).Select(error => error.ErrorMessage).Order());
    }

    [Fact]
    public void TargetType_ReturnsExpectedType()
    {
        var resolver = new ValidatorResolver<TestEntity>();

        Assert.Equal(typeof(TestEntity), resolver.TargetType);
    }

    [Fact]
    public void Resolve_WithNullServiceProvider_ThrowsArgumentNullException()
    {
        var resolver = new ValidatorResolver<TestEntity>();

        Assert.Throws<ArgumentNullException>(() => resolver.Resolve(null!));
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

    private sealed class FailingValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [new ValidationResult("first")];
    }

    private sealed class AnotherFailingValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [new ValidationResult("second")];
    }
}
