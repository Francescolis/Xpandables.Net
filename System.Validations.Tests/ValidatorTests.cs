namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

public sealed class ValidatorTests
{
    [Fact]
    public void Validate_WithConcreteValidator_ReturnsResults()
    {
        var validator = new TestValidator();
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = validator.Validate(entity);

        Assert.Empty(results);
    }

    [Fact]
    public async Task ValidateAsync_WithConcreteValidator_ReturnsResults()
    {
        var validator = new TestValidator();
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(entity);

        Assert.Empty(results);
    }

    [Fact]
    public void Validate_ThroughIValidatorInterface_CallsGenericValidate()
    {
        IValidator validator = new TestValidator();
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = validator.Validate(entity);

        Assert.Empty(results);
    }

    [Fact]
    public async Task ValidateAsync_ThroughIValidatorInterface_CallsGenericValidateAsync()
    {
        IValidator validator = new TestValidator();
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(entity);

        Assert.Empty(results);
    }

    [Fact]
    public void Order_Default_ReturnsZero()
    {
        var validator = new TestValidator();

        Assert.Equal(0, validator.Order);
    }

    [Fact]
    public void Order_Virtual_CanBeOverridden()
    {
        var validator = new OrderedValidator();

        Assert.Equal(5, validator.Order);
    }

    [Fact]
    public void DefaultValidator_WithValidEntity_ReturnsEmpty()
    {
        var validator = new DefaultValidator<ValidatableEntity>();
        var entity = new ValidatableEntity { Name = "test", Age = 25 };
		IReadOnlyCollection<ValidationResult> results = validator.Validate(entity);

        Assert.Empty(results);
    }

    [Fact]
    public void DefaultValidator_WithInvalidEntity_ReturnsErrors()
    {
        var validator = new DefaultValidator<ValidatableEntity>();
        var entity = new ValidatableEntity { Name = null!, Age = 200 };
		IReadOnlyCollection<ValidationResult> results = validator.Validate(entity);

        Assert.NotEmpty(results);
    }

    [Fact]
    public async Task DefaultValidator_ValidateAsync_WithValidEntity_ReturnsEmpty()
    {
        var validator = new DefaultValidator<ValidatableEntity>();
        var entity = new ValidatableEntity { Name = "test", Age = 25 };
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(entity);

        Assert.Empty(results);
    }

    [Fact]
    public async Task DefaultValidator_ValidateAsync_WithInvalidEntity_ReturnsErrors()
    {
        var validator = new DefaultValidator<ValidatableEntity>();
        var entity = new ValidatableEntity { Name = null!, Age = 200 };
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(entity);

        Assert.NotEmpty(results);
    }

    [Fact]
    public void ServiceProvider_CanBeSetViaConstructor()
    {
        var serviceProvider = new TestServiceProvider();
        var validator = new ServiceProviderValidator(serviceProvider);

        Assert.Same(serviceProvider, validator.GetServiceProvider());
    }

    [Fact]
    public async Task ValidateAsync_Default_CallsValidate()
    {
        var validator = new TrackingValidator();
        var entity = new TestEntity { Name = "test" };
        _ = await validator.ValidateAsync(entity);

        Assert.True(validator.ValidateCalled);
    }

    private sealed record TestEntity : IRequiresValidation
    {
        public string Name { get; init; } = string.Empty;
        public int Age { get; init; }
    }

    private sealed record ValidatableEntity : IRequiresValidation
    {
        [Required]
        public string? Name { get; init; }

        [Range(1, 100)]
        public int Age { get; init; }
    }

    private sealed class TestValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    private sealed class OrderedValidator : Validator<TestEntity>
    {
        public override int Order => 5;

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    private sealed class TrackingValidator : Validator<TestEntity>
    {
        public bool ValidateCalled { get; private set; }

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance)
        {
            ValidateCalled = true;
            return [];
        }
    }

    private sealed class ServiceProviderValidator : Validator<TestEntity>
    {
        public ServiceProviderValidator(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
        }

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];

        public IServiceProvider? GetServiceProvider() => ServiceProvider;
    }

    private sealed class TestServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
