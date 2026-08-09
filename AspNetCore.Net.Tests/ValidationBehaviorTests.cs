namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;
using System.Handlers;
using System.Results;

public sealed class ValidationBehaviorTests
{
    [Fact]
    public async Task HandleAsync_ThrowsArgumentNullException_WhenContextIsNull()
    {
        var validator = new TestCompositeValidator();
        var sut = new ValidationBehavior<TestRequest, string>(validator);

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.HandleAsync(null!, () => new ValueTask<string>("ok"), CancellationToken.None).AsTask());
        Assert.Equal("context", exception.ParamName);
    }

    [Fact]
    public async Task HandleAsync_ThrowsArgumentNullException_WhenNextHandlerIsNull()
    {
        var validator = new TestCompositeValidator();
        var sut = new ValidationBehavior<TestRequest, string>(validator);
        var request = new TestRequest();

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.HandleAsync(request, null!, CancellationToken.None).AsTask());
        Assert.Equal("nextHandler", exception.ParamName);
    }

    [Fact]
    public async Task HandleAsync_ThrowsMultipleValidationException_WhenValidationFails()
    {
        var validator = new TestCompositeValidator
        {
            ValidationResults =
            [
                new ValidationResult("Name is required", ["Name"]),
                new ValidationResult("Email is invalid", ["Email"])
            ]
        };
        var sut = new ValidationBehavior<TestRequest, string>(validator);
        var request = new TestRequest();

		MultipleValidationException exception = await Assert.ThrowsAsync<MultipleValidationException>(() =>
            sut.HandleAsync(request, () => new ValueTask<string>("ok"), CancellationToken.None).AsTask());

        Assert.Equal(2, exception.ValidationResults.Count());
    }

    [Fact]
    public async Task HandleAsync_CallsNextHandler_WhenValidationSucceeds()
    {
        var validator = new TestCompositeValidator();
        var sut = new ValidationBehavior<TestRequest, string>(validator);
        var request = new TestRequest();

        var result = await sut.HandleAsync(
            request,
            () => new ValueTask<string>("success"),
            CancellationToken.None);

        Assert.Equal("success", result);
    }

    [Fact]
    public async Task HandleAsync_DoesNotCallNextHandler_WhenValidationFails()
    {
        var validator = new TestCompositeValidator
        {
            ValidationResults = [new ValidationResult("Error", ["Field"])]
        };
        var sut = new ValidationBehavior<TestRequest, string>(validator);
        var request = new TestRequest();
        bool nextCalled = false;

        await Assert.ThrowsAsync<MultipleValidationException>(() =>
            sut.HandleAsync(request, () =>
            {
                nextCalled = true;
                return new ValueTask<string>("ok");
            }, CancellationToken.None).AsTask());

        Assert.False(nextCalled);
    }

    [Fact]
    public async Task HandleAsync_ThrowsMultipleValidationException_WithCorrectErrorMessages()
    {
        var validator = new TestCompositeValidator
        {
            ValidationResults = [new ValidationResult("Field is invalid", ["MyField"])]
        };
        var sut = new ValidationBehavior<TestRequest, string>(validator);
        var request = new TestRequest();

		MultipleValidationException exception = await Assert.ThrowsAsync<MultipleValidationException>(() =>
            sut.HandleAsync(request, () => new ValueTask<string>("ok"), CancellationToken.None).AsTask());

		ValidationResult error = Assert.Single(exception.ValidationResults);
        Assert.Equal("Field is invalid", error.ErrorMessage);
        Assert.Contains("MyField", error.MemberNames);
    }

    [Fact]
    public async Task HandleAsync_CallsValidator_WithCorrectRequest()
    {
        var request = new TestRequest();
        var validator = new TestCompositeValidator();
        var sut = new ValidationBehavior<TestRequest, string>(validator);

        await sut.HandleAsync(
            request,
            () => new ValueTask<string>("ok"),
            CancellationToken.None);

        Assert.Same(request, validator.ValidatedInstance);
    }

    private sealed class TestRequest : IRequest<string>, IRequiresValidation;

    private sealed class TestCompositeValidator : ICompositeValidator<TestRequest>
    {
        public IReadOnlyCollection<ValidationResult> ValidationResults { get; set; } = [];
        public TestRequest? ValidatedInstance { get; private set; }

        public int Order => 0;

        public IReadOnlyCollection<ValidationResult> Validate(TestRequest instance)
        {
            ValidatedInstance = instance;
            return ValidationResults;
        }

        public ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(TestRequest instance, CancellationToken cancellationToken = default)
        {
            ValidatedInstance = instance;
            return new ValueTask<IReadOnlyCollection<ValidationResult>>(ValidationResults);
        }

        IReadOnlyCollection<ValidationResult> IValidator.Validate(object instance) =>
            Validate((TestRequest)instance);

        ValueTask<IReadOnlyCollection<ValidationResult>> IValidator.ValidateAsync(object instance, CancellationToken cancellationToken) =>
            ValidateAsync((TestRequest)instance, cancellationToken);
    }
}
