namespace AspNetCore.Net.Tests;

using System.Data;
using System.Handlers;
using System.Results;

public sealed class DataUnitOfWorkBehaviorTests
{
    [Fact]
    public async Task HandleAsync_ThrowsArgumentNullException_WhenContextIsNull()
    {
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(new TestUnitOfWork(new TestTransaction()));

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.HandleAsync(null!, () => new ValueTask<string>("ok"), CancellationToken.None).AsTask());
        Assert.Equal("context", exception.ParamName);
    }

    [Fact]
    public async Task HandleAsync_ThrowsArgumentNullException_WhenNextHandlerIsNull()
    {
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(new TestUnitOfWork(new TestTransaction()));
        var request = new TestRequest();

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.HandleAsync(request, null!, CancellationToken.None).AsTask());
        Assert.Equal("nextHandler", exception.ParamName);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenUnitOfWorkIsNull()
    {
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() => new DataUnitOfWorkBehavior<TestRequest, string>(null!));
        Assert.Equal("unitOfWork", exception.ParamName);
    }

    [Fact]
    public async Task HandleAsync_BeginsTransaction_WhenUnitOfWorkIsProvided()
    {
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(unitOfWork);
        var request = new TestRequest();

        await sut.HandleAsync(
            request,
            () => new ValueTask<string>("done"),
            CancellationToken.None);

        Assert.True(unitOfWork.BeginTransactionCalled);
    }

    [Fact]
    public async Task HandleAsync_CommitsTransaction_OnSuccess()
    {
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(unitOfWork);
        var request = new TestRequest();

        await sut.HandleAsync(
            request,
            () => new ValueTask<string>("done"),
            CancellationToken.None);

        Assert.True(transaction.Committed);
        Assert.False(transaction.RolledBack);
    }

    [Fact]
    public async Task HandleAsync_RollsBackTransaction_OnException()
    {
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(unitOfWork);
        var request = new TestRequest();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.HandleAsync(
                request,
                () => throw new InvalidOperationException("fail"),
                CancellationToken.None).AsTask());

        Assert.Equal("fail", exception.Message);
        Assert.True(transaction.Disposed);
        Assert.False(transaction.Committed);
    }

    [Fact]
    public async Task HandleAsync_ReturnsResponse_OnSuccess()
    {
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(unitOfWork);
        var request = new TestRequest();

        var result = await sut.HandleAsync(
            request,
            () => new ValueTask<string>("transaction-result"),
            CancellationToken.None);

        Assert.Equal("transaction-result", result);
    }

    [Fact]
    public async Task HandleAsync_DisposesTransaction_AfterCommit()
    {
        var transaction = new TestTransaction();
        var unitOfWork = new TestUnitOfWork(transaction);
        var sut = new DataUnitOfWorkBehavior<TestRequest, string>(unitOfWork);
        var request = new TestRequest();

        await sut.HandleAsync(
            request,
            () => new ValueTask<string>("done"),
            CancellationToken.None);

        Assert.True(transaction.Disposed);
    }

    [Fact] // a redirect is not a failure, the unit of work commits
    public async Task HandleAsync_CommitsTransaction_OnARedirectResult()
    {
        var transaction = new TestTransaction();
        var sut = new DataUnitOfWorkBehavior<ResultRequest, Result>(new TestUnitOfWork(transaction));

        _ = await sut.HandleAsync(new ResultRequest(), () => new ValueTask<Result>(Result.Success(System.Net.HttpStatusCode.SeeOther)), CancellationToken.None);

        Assert.True(transaction.Committed);
    }

    [Fact]
    public async Task HandleAsync_DoesNotCommit_OnAFailureResult()
    {
        var transaction = new TestTransaction();
        var sut = new DataUnitOfWorkBehavior<ResultRequest, Result>(new TestUnitOfWork(transaction));

        _ = await sut.HandleAsync(new ResultRequest(), () => new ValueTask<Result>(Result.Failure()), CancellationToken.None);

        Assert.False(transaction.Committed);
    }

    private sealed class ResultRequest : IRequest<Result>, IRequiresDataUnitOfWork;

    private sealed class TestRequest : IRequest<string>, IRequiresDataUnitOfWork;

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
        public void OnCommitted(Func<CancellationToken, ValueTask> callback) => _onCommitted.Add(() => callback(CancellationToken.None).AsTask().GetAwaiter().GetResult());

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
