namespace System.Validations.Tests;

using System.ComponentModel.DataAnnotations;

public sealed class CompositeValidatorTests
{
    [Fact]
    public void Validate_WithMultipleValidators_AggregatesResults()
    {
        var validators = new IValidator<TestEntity>[]
        {
            new FailValidator("error A"),
            new FailValidator("error B"),
        };
        var composite = new CompositeValidator<TestEntity>(validators);
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = composite.Validate(entity);

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public void Validate_WithNoErrors_ReturnsEmpty()
    {
        var validators = new IValidator<TestEntity>[]
        {
            new PassValidator(),
        };
        var composite = new CompositeValidator<TestEntity>(validators);
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = composite.Validate(entity);

        Assert.Empty(results);
    }

    [Fact]
    public void Validate_OrdersByOrderProperty()
    {
        var executionOrder = new List<string>();
        var validators = new IValidator<TestEntity>[]
        {
            new OrderTrackingValidator(2, _ => executionOrder.Add("second")),
            new OrderTrackingValidator(1, _ => executionOrder.Add("first")),
        };
        var composite = new CompositeValidator<TestEntity>(validators);
        var entity = new TestEntity { Name = "test" };
        _ = composite.Validate(entity);

        Assert.Equal(["first", "second"], executionOrder);
    }

    [Fact]
    public async Task ValidateAsync_Sequential_OrdersByOrderProperty()
    {
        var executionOrder = new List<string>();
        var validators = new IValidator<TestEntity>[]
        {
            new OrderTrackingValidator(2, _ => executionOrder.Add("second")),
            new OrderTrackingValidator(1, _ => executionOrder.Add("first")),
        };
        var composite = new CompositeValidator<TestEntity>(validators);
        var entity = new TestEntity { Name = "test" };
        _ = await composite.ValidateAsync(entity);

        Assert.Equal(["first", "second"], executionOrder);
    }

    [Fact]
    public async Task ValidateAsync_Parallel_CompletesSuccessfully()
    {
        var validators = new IValidator<TestEntity>[]
        {
            new PassValidator(),
            new FailValidator("parallel error"),
        };
        var composite = new CompositeValidator<TestEntity>(validators, enableParallelValidation: true);
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = await composite.ValidateAsync(entity);

        Assert.Single(results);
    }

    [Fact]
    public async Task ValidateAsync_Parallel_WithAllPassing_ReturnsEmpty()
    {
        var validators = new IValidator<TestEntity>[]
        {
            new PassValidator(),
            new PassValidator(),
        };
        var composite = new CompositeValidator<TestEntity>(validators, enableParallelValidation: true);
        var entity = new TestEntity { Name = "test" };
		IReadOnlyCollection<ValidationResult> results = await composite.ValidateAsync(entity);

        Assert.Empty(results);
    }

    [Fact]
    public void Constructor_WithNullValidators_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CompositeValidator<TestEntity>(null!));
    }

    [Fact]
    public void Validate_WithEmptyValidators_Throws()
    {
        // A type to validate without any validator is a configuration error, not a valid instance.
        var composite = new CompositeValidator<TestEntity>([]);
        var entity = new TestEntity { Name = "test" };

        Assert.Throws<InvalidOperationException>(() => composite.Validate(entity));
    }

    [Fact]
    public async Task ValidateAsync_Sequential_WithEmptyValidators_Throws()
    {
        var composite = new CompositeValidator<TestEntity>([]);
        var entity = new TestEntity { Name = "test" };

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await composite.ValidateAsync(entity));
    }

    [Fact]
    public async Task ValidateAsync_Parallel_WithEmptyValidators_Throws()
    {
        var composite = new CompositeValidator<TestEntity>([], enableParallelValidation: true);
        var entity = new TestEntity { Name = "test" };

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await composite.ValidateAsync(entity));
    }

    [Fact]
    public void Validate_ImplementsICompositeValidator()
    {
        var composite = new CompositeValidator<TestEntity>([]);

        Assert.IsAssignableFrom<ICompositeValidator<TestEntity>>(composite);
    }

    private sealed record TestEntity : IRequiresValidation
    {
        public string Name { get; init; } = string.Empty;
    }

    private sealed class PassValidator : Validator<TestEntity>
    {
        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [];
    }

    private sealed class FailValidator : Validator<TestEntity>
    {
        private readonly string _error;

        public FailValidator(string error) => _error = error;

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance) =>
            [new ValidationResult(_error)];
    }

    private sealed class OrderTrackingValidator : Validator<TestEntity>
    {
        private readonly int _order;
        private readonly Action<TestEntity> _action;

        public OrderTrackingValidator(int order, Action<TestEntity> action)
        {
            _order = order;
            _action = action;
        }

        public override int Order => _order;

        public override IReadOnlyCollection<ValidationResult> Validate(TestEntity instance)
        {
            _action(instance);
            return [];
        }
    }
}
