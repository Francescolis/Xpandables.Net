using System.Data.Common;

namespace System.Data.Tests;

public sealed class DataTransactionTests
{
    [Fact]
    public void Constructor_Should_Wrap_DbTransaction()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        Assert.Same(dbTrans, transaction.DbTransaction);
        Assert.False(transaction.IsCompleted);
        Assert.False(transaction.IsCommitted);
        Assert.False(transaction.IsRolledBack);
    }

    [Fact]
    public void Constructor_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => new DataTransaction(null!));
    }

    [Fact]
    public void Commit_Should_Mark_As_Committed()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        transaction.Commit();

        Assert.True(transaction.IsCompleted);
        Assert.True(transaction.IsCommitted);
        Assert.False(transaction.IsRolledBack);
    }

    [Fact]
    public async Task CommitAsync_Should_Mark_As_Committed()
    {
        await using var dbTrans = new FakeDbTransaction();
        await using var transaction = new DataTransaction(dbTrans);

        await transaction.CommitAsync();

        Assert.True(transaction.IsCompleted);
        Assert.True(transaction.IsCommitted);
    }

    [Fact]
    public void Rollback_Should_Mark_As_RolledBack()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        transaction.Rollback();

        Assert.True(transaction.IsCompleted);
        Assert.True(transaction.IsRolledBack);
        Assert.False(transaction.IsCommitted);
    }

    [Fact]
    public async Task RollbackAsync_Should_Mark_As_RolledBack()
    {
        await using var dbTrans = new FakeDbTransaction();
        await using var transaction = new DataTransaction(dbTrans);

        await transaction.RollbackAsync();

        Assert.True(transaction.IsCompleted);
        Assert.True(transaction.IsRolledBack);
    }

    [Fact]
    public void Double_Commit_Should_Throw()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        transaction.Commit();

		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => transaction.Commit());
        Assert.Contains("committed", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Commit_After_Rollback_Should_Throw()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        transaction.Rollback();

        Assert.Throws<InvalidOperationException>(() => transaction.Commit());
    }

    [Fact]
    public void Rollback_After_Commit_Should_Throw()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        transaction.Commit();

        Assert.Throws<InvalidOperationException>(() => transaction.Rollback());
    }

    [Fact]
    public void Dispose_Without_Commit_Should_Rollback()
    {
        var dbTrans = new FakeDbTransaction();
        var transaction = new DataTransaction(dbTrans);

        transaction.Dispose();

        Assert.True(dbTrans.WasRolledBack);
        Assert.True(transaction.IsRolledBack);
    }

    [Fact]
    public async Task DisposeAsync_Without_Commit_Should_Rollback()
    {
        var dbTrans = new FakeDbTransaction();
        var transaction = new DataTransaction(dbTrans);

        await transaction.DisposeAsync();

        Assert.True(dbTrans.WasRolledBack);
        Assert.True(transaction.IsRolledBack);
    }

    [Fact]
    public void Dispose_After_Commit_Should_Not_Rollback()
    {
        var dbTrans = new FakeDbTransaction();
        var transaction = new DataTransaction(dbTrans);

        transaction.Commit();
        transaction.Dispose();

        Assert.False(dbTrans.WasRolledBack);
        Assert.True(transaction.IsCommitted);
    }

    [Fact]
    public void IsolationLevel_Should_Be_From_Underlying()
    {
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans);

        Assert.Equal(IsolationLevel.ReadCommitted, transaction.IsolationLevel);
    }

    [Fact]
    public void OnCompleted_Callback_Should_Be_Invoked_On_Commit()
    {
        bool invoked = false;
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans, () => invoked = true);

        transaction.Commit();

        Assert.True(invoked);
    }

    [Fact]
    public void OnCompleted_Callback_Should_Be_Invoked_On_Rollback()
    {
        bool invoked = false;
        using var dbTrans = new FakeDbTransaction();
        using var transaction = new DataTransaction(dbTrans, () => invoked = true);

        transaction.Rollback();

        Assert.True(invoked);
    }

    [Fact]
    public void Dispose_RollbackThrows_CompletesAsRolledBack()
    {
        int completed = 0;
        var dbTrans = new FakeDbTransaction { FailRollback = true };
        var transaction = new DataTransaction(dbTrans, () => completed++);

        transaction.Dispose();

        Assert.True(transaction.IsRolledBack);
        Assert.Equal(1, completed);
    }

    [Fact]
    public async Task DisposeAsync_RollbackThrows_CompletesAsRolledBack()
    {
        int completed = 0;
        var dbTrans = new FakeDbTransaction { FailRollback = true };
        var transaction = new DataTransaction(dbTrans, () => completed++);

        await transaction.DisposeAsync();

        Assert.True(transaction.IsRolledBack);
        Assert.Equal(1, completed);
    }
}

internal sealed class FakeDbTransaction : DbTransaction
{
    private bool _disposed;

    public bool WasRolledBack { get; private set; }
    public bool FailRollback { get; init; }
    public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

    protected override DbConnection? DbConnection => null;

    public override void Commit()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public override void Rollback()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (FailRollback) throw new InvalidOperationException("The connection is broken.");
        WasRolledBack = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
        }
        await base.DisposeAsync();
    }

    public override Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.CompletedTask;
    }

    public override Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (FailRollback) throw new InvalidOperationException("The connection is broken.");
        WasRolledBack = true;
        return Task.CompletedTask;
    }
}
