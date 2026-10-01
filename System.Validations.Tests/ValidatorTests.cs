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
    public async Task ValidateAsync_Default_CallsValidate()
    {
        var validator = new TrackingValidator();
        var entity = new TestEntity { Name = "test" };
        _ = await validator.ValidateAsync(entity);

        Assert.True(validator.ValidateCalled);
    }

    internal sealed record TestEntity : IRequiresValidation
    {
        public string Name { get; init; } = string.Empty;
        public int Age { get; init; }
    }

    internal sealed record ValidatableEntity : IRequiresValidation
    {
        [Required]
        public string? Name { get; init; }

        [Range(1, 100)]
        public int Age { get; init; }
    }

    internal sealed class TestValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    internal sealed class OrderedValidator : Validator<TestEntity>
    {
        public override int Order => 5;

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    internal sealed class TrackingValidator : Validator<TestEntity>
    {
        public bool ValidateCalled { get; private set; }

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance)
        {
            ValidateCalled = true;
            return [];
        }
    }
}
