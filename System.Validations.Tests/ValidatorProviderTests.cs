namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

public sealed class ValidatorProviderTests
{
    [Fact]
    public void TryGetValidator_ByType_WithValidType_ReturnsValidator()
    {
        var factory = new TestValidatorFactory(new TestValidator());
        var provider = new ValidatorProvider(factory);
		IValidator? result = provider.TryGetValidator(typeof(TestEntity));

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void TryGetValidator_ByType_WithNoValidator_ReturnsNull()
    {
        var factory = new TestValidatorFactory(validator: null);
        var provider = new ValidatorProvider(factory);
		IValidator? result = provider.TryGetValidator(typeof(TestEntity));

        Assert.Null(result);
    }

    [Fact]
    public void TryGetValidator_ByType_WithNonIRequiresValidationType_ThrowsArgumentException()
    {
        var factory = new TestValidatorFactory(validator: null);
        var provider = new ValidatorProvider(factory);

        Assert.Throws<ArgumentException>(() => provider.TryGetValidator(typeof(string)));
    }

    [Fact]
    public void TryGetValidator_ByType_WithNullType_ThrowsArgumentNullException()
    {
        var factory = new TestValidatorFactory(validator: null);
        var provider = new ValidatorProvider(factory);

        Assert.Throws<ArgumentNullException>(() => provider.TryGetValidator(null!));
    }

    [Fact]
    public void TryGetValidator_Generic_WithValidator_ReturnsValidator()
    {
        var factory = new TestValidatorFactory(new TestValidator());
        var provider = new ValidatorProvider(factory);
		IValidator? result = provider.TryGetValidator<TestEntity>();

        Assert.IsType<TestValidator>(result);
    }

    [Fact]
    public void TryGetValidator_Generic_WithNoValidator_ReturnsNull()
    {
        var factory = new TestValidatorFactory(validator: null);
        var provider = new ValidatorProvider(factory);
		IValidator? result = provider.TryGetValidator<TestEntity>();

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

    private sealed class TestValidatorFactory : IValidatorFactory
    {
        private readonly IValidator? _validator;

        public TestValidatorFactory(IValidator? validator) => _validator = validator;

        public IValidator? CreateValidator(Type type) => _validator;

        public IValidator<TArgument>? CreateValidator<TArgument>()
            where TArgument : class, IRequiresValidation =>
            (IValidator<TArgument>?)_validator;
    }
}
