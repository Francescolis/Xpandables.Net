namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;
using System.Results;

public sealed class BehaviorIntegrationTests
{
    [Fact]
    public async Task FullPipeline_WithValidationAndUnitOfWork_ExecutesSuccessfully()
    {
        var request = new TestCommand("valid");
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var compositeValidator = new TestCompositeValidator();
        var validationBehavior = new ValidationBehavior<TestCommand, string>(compositeValidator);
        var unitOfWorkBehavior = new DataUnitOfWorkBehavior<TestCommand, string>(unitOfWork);

        string result = await ExecutePipelineAsync(
            request,
            validationBehavior,
            unitOfWorkBehavior,
            async () =>
            {
                await Task.Delay(1);
                return "success";
            });

        Assert.Equal("success", result);
        Assert.True(unitOfWork.BeginTransactionCalled, "Transaction should have been started");
        Assert.True(transaction.Committed, "Transaction should have been committed");
        Assert.False(transaction.RolledBack, "Transaction should not have been rolled back");
    }

    [Fact]
    public async Task FullPipeline_WhenValidationFails_ThrowsMultipleValidationException()
    {
        var request = new TestCommand("valid");
        var compositeValidator = new TestCompositeValidator
        {
            ValidationResults = [new ValidationResult("Command is invalid", ["Command"])]
        };
        var validationBehavior = new ValidationBehavior<TestCommand, string>(compositeValidator);
        var unitOfWorkBehavior = new DataUnitOfWorkBehavior<TestCommand, string>(null);

		MultipleValidationException exception = await Assert.ThrowsAsync<MultipleValidationException>(() =>
            ExecutePipelineAsync(
                request,
                validationBehavior,
                unitOfWorkBehavior,
                async () =>
                {
                    await Task.Delay(1);
                    return "success";
                }));

        Assert.Single(exception.ValidationResults);
    }

    [Fact]
    public async Task FullPipeline_WhenHandlerThrows_RollsBackTransaction()
    {
        var request = new TestCommand("valid");
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var compositeValidator = new TestCompositeValidator();
        var validationBehavior = new ValidationBehavior<TestCommand, string>(compositeValidator);
        var unitOfWorkBehavior = new DataUnitOfWorkBehavior<TestCommand, string>(unitOfWork);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ExecutePipelineAsync(
                request,
                validationBehavior,
                unitOfWorkBehavior,
                async () =>
                {
                    await Task.Delay(1);
                    throw new InvalidOperationException("Handler failed");
                }));

        Assert.Equal("Handler failed", exception.Message);
        Assert.True(unitOfWork.BeginTransactionCalled, "Transaction should have been started");
        Assert.True(transaction.Disposed, "The transaction should have been disposed, which rolls it back");
        Assert.False(transaction.Committed, "Transaction should not have been committed");
    }

    [Fact]
    public async Task FullPipeline_ValidationFailsBeforeUnitOfWork_NoTransactionStarted()
    {
        var request = new TestCommand("invalid");
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var compositeValidator = new TestCompositeValidator
        {
            ValidationResults = [new ValidationResult("Invalid", ["Field"])]
        };
        var validationBehavior = new ValidationBehavior<TestCommand, string>(compositeValidator);
        var unitOfWorkBehavior = new DataUnitOfWorkBehavior<TestCommand, string>(unitOfWork);

        await Assert.ThrowsAsync<MultipleValidationException>(() =>
            ExecutePipelineAsync(
                request,
                validationBehavior,
                unitOfWorkBehavior,
                async () =>
                {
                    await Task.Delay(1);
                    return "should-not-reach";
                }));

        Assert.False(unitOfWork.BeginTransactionCalled, "Transaction should not have been started when validation fails");
        Assert.False(transaction.Committed);
        Assert.False(transaction.RolledBack);
    }

    [Fact]
    public async Task FullPipeline_WithoutUnitOfWork_ValidationStillWorks()
    {
        var request = new TestCommand("valid");
        var compositeValidator = new TestCompositeValidator();
        var validationBehavior = new ValidationBehavior<TestCommand, string>(compositeValidator);
        var unitOfWorkBehavior = new DataUnitOfWorkBehavior<TestCommand, string>(null);

        string result = await ExecutePipelineAsync(
            request,
            validationBehavior,
            unitOfWorkBehavior,
            async () =>
            {
                await Task.Delay(1);
                return "no-uow";
            });

        Assert.Equal("no-uow", result);
    }

    private static async Task<TResponse> ExecutePipelineAsync<TRequest, TResponse>(
        TRequest request,
        ValidationBehavior<TRequest, TResponse> validationBehavior,
        DataUnitOfWorkBehavior<TRequest, TResponse> unitOfWorkBehavior,
        Func<Task<TResponse>> handler)
        where TRequest : class, IRequest<TResponse>, IRequiresValidation, IRequiresDataUnitOfWork
    {
        async ValueTask<TResponse> HandleAfterUnitOfWork()
        {
            return await unitOfWorkBehavior.HandleAsync(
                request,
                async () =>
                {
					TResponse? response = await handler();
                    return response;
                },
                CancellationToken.None);
        }

        return await validationBehavior.HandleAsync(
            request,
            () => HandleAfterUnitOfWork(),
            CancellationToken.None);
    }

    private sealed class TestCommand : IRequest<string>, IRequiresValidation, IRequiresDataUnitOfWork
    {
        public string Name { get; }
        public TestCommand(string name) => Name = name;
    }

    private sealed class TestCompositeValidator : ICompositeValidator<TestCommand>
    {
        public IReadOnlyCollection<ValidationResult> ValidationResults { get; set; } = [];
        public TestCommand? ValidatedInstance { get; private set; }

        public int Order => 0;

        public IReadOnlyCollection<ValidationResult> Validate(TestCommand instance)
        {
            ValidatedInstance = instance;
            return ValidationResults;
        }

        public ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(TestCommand instance, CancellationToken cancellationToken = default)
        {
            ValidatedInstance = instance;
            return new ValueTask<IReadOnlyCollection<ValidationResult>>(ValidationResults);
        }

        IReadOnlyCollection<ValidationResult> IValidator.Validate(object instance) =>
            Validate((TestCommand)instance);

        ValueTask<IReadOnlyCollection<ValidationResult>> IValidator.ValidateAsync(object instance, CancellationToken cancellationToken) =>
            ValidateAsync((TestCommand)instance, cancellationToken);
    }

    private sealed class TestUnitOfWork : IDataUnitOfWork
    {
        private readonly TestTransaction _transaction;
        public bool BeginTransactionCalled { get; private set; }
        public IDataConnectionScope ConnectionScope => throw new NotImplementedException();
        // Active only once begun and until completed, as a real unit of work reports it.
        public IDataTransaction? CurrentTransaction => BeginTransactionCalled && !_transaction.IsCompleted ? _transaction : null;
        public bool HasActiveTransaction => CurrentTransaction is not null;

        public TestUnitOfWork(TestTransaction transaction) => _transaction = transaction;

        public Task<IDataTransaction> BeginTransactionAsync(
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            CancellationToken cancellationToken = default)
        {
            BeginTransactionCalled = true;
            return Task.FromResult<IDataTransaction>(_transaction);
        }

        public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
        {
            BeginTransactionCalled = true;
            return _transaction;
        }

        public IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class =>
            throw new NotImplementedException();

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TestTransaction : IDataTransaction
    {
        public bool Committed { get; private set; }
        public bool RolledBack { get; private set; }
        public bool Disposed { get; private set; }
        public System.Data.Common.DbTransaction DbTransaction => throw new NotImplementedException();
        public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        public bool IsCompleted => Committed || RolledBack;
        public bool IsCommitted => Committed;
        public bool IsRolledBack => RolledBack;

        private readonly List<Action> _onCommitted = [];

        public void OnCommitted(Action callback) => _onCommitted.Add(callback);

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Committed = true;
            _onCommitted.ForEach(static callback => callback());
            return Task.CompletedTask;
        }

        public void Commit()
        {
            Committed = true;
            _onCommitted.ForEach(static callback => callback());
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            RolledBack = true;
            return Task.CompletedTask;
        }

        public void Rollback() => RolledBack = true;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
