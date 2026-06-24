using System.Data.Common;

namespace System.Data.Tests;

public sealed class DataConnectionScopeTests
{
    [Fact]
    public void Constructor_Should_Wrap_Connection()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);

        Assert.Same(connection, scope.Connection);
        Assert.Null(scope.CurrentTransaction);
        Assert.False(scope.HasActiveTransaction);
    }

    [Fact]
    public void Constructor_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => new DataConnectionScope(null!));
    }

    [Fact]
    public void CreateCommand_Should_Return_Command_With_Connection()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);

        DbCommand command = scope.CreateCommand();

        Assert.NotNull(command);
        Assert.Same(connection, command.Connection);
        Assert.Null(command.Transaction);
    }

    [Fact]
    public void CreateCommand_With_ActiveTransaction_Should_Set_Transaction()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);
        IDataTransaction transaction = scope.BeginTransaction();

        DbCommand command = scope.CreateCommand();

        Assert.NotNull(command.Transaction);
        Assert.Same(transaction.DbTransaction, command.Transaction);
    }

    [Fact]
    public void CreateCommand_With_QueryResult_Should_Set_CommandText_And_Parameters()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);
        var queryResult = new SqlQueryResult("SELECT 1", [new SqlParameter("p1", 42)]);

        DbCommand command = scope.CreateCommand(queryResult);

        Assert.Equal("SELECT 1", command.CommandText);
        Assert.Equal(1, command.Parameters.Count);
    }

    [Fact]
    public void BeginTransaction_Should_Return_Active_Transaction()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);

        IDataTransaction transaction = scope.BeginTransaction();

        Assert.NotNull(transaction);
        Assert.Same(transaction, scope.CurrentTransaction);
        Assert.True(scope.HasActiveTransaction);
    }

    [Fact]
    public void BeginTransaction_Should_Throw_If_Already_Active()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);
        
        scope.BeginTransaction();

        Assert.Throws<InvalidOperationException>(() => scope.BeginTransaction());
    }

    [Fact]
    public void BeginTransaction_Should_Throw_If_Disposed()
    {
        var scope = new DataConnectionScope(new FakeConnection());
        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => scope.BeginTransaction());
    }

    [Fact]
    public void BeginTransaction_Should_Throw_TransactionActive_When_HasActiveTransaction_True()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);

        scope.BeginTransaction();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.BeginTransaction());
        Assert.Contains("already active", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BeginTransactionAsync_Should_Return_Active_Transaction()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);

        IDataTransaction transaction = await scope.BeginTransactionAsync();

        Assert.NotNull(transaction);
        Assert.True(scope.HasActiveTransaction);
    }

    [Fact]
    public void Transaction_Completed_Should_Clear_CurrentTransaction()
    {
        using var connection = new FakeConnection();
        connection.Open();
        using var scope = new DataConnectionScope(connection);
        IDataTransaction transaction = scope.BeginTransaction();

        transaction.Commit();

        Assert.Null(scope.CurrentTransaction);
        Assert.False(scope.HasActiveTransaction);
    }

    [Fact]
    public void EnsureOpenAsync_Should_Open_Connection()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);

        Assert.Equal(ConnectionState.Closed, connection.State);

        scope.EnsureOpen();

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task EnsureOpenAsync_Should_Open_Connection_Async()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);

        await scope.EnsureOpenAsync();

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public void EnsureOpen_Should_Be_Idempotent()
    {
        using var connection = new FakeConnection();
        using var scope = new DataConnectionScope(connection);

        scope.EnsureOpen();
        scope.EnsureOpen();

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public void Dispose_Should_Dispose_Connection()
    {
        var connection = new FakeConnection();
        var scope = new DataConnectionScope(connection);

        scope.Dispose();

        Assert.True(connection.IsDisposed);
    }

    [Fact]
    public void Dispose_Should_Throw_ObjectDisposedException_On_Use()
    {
        var scope = new DataConnectionScope(new FakeConnection());
        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => scope.Connection);
        Assert.Throws<ObjectDisposedException>(() => scope.CreateCommand());
    }
}

internal sealed class FakeConnection : DbConnection
{
    private ConnectionState _state;
    private bool _isDisposed;

    public bool IsDisposed => _isDisposed;

    public override string ConnectionString { get; set; } = "Data Source=:memory:";
    public override string Database => "test";
    public override string DataSource => ":memory:";
    public override string ServerVersion => "1.0";

    public override ConnectionState State
    {
        get
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            return _state;
        }
    }

    public override void Open()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        _state = ConnectionState.Open;
    }

    public override void Close()
    {
        _state = ConnectionState.Closed;
    }

    public override void ChangeDatabase(string databaseName) { }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        => new FakeDbTransaction();

    protected override DbCommand CreateDbCommand()
        => new FakeDbCommandWithConnection { Connection = this };

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _state = ConnectionState.Closed;
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _state = ConnectionState.Closed;
        }
        await base.DisposeAsync();
    }
}

internal sealed class FakeDbCommandWithConnection : DbCommand
{
    public override string CommandText { get; set; } = string.Empty;
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    public override bool DesignTimeVisible { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbTransaction? DbTransaction { get; set; }

    private readonly FakeDbParameterCollection _parameters = new([]);
    protected override DbParameterCollection DbParameterCollection => _parameters;

    public override void Cancel() { }
    public override int ExecuteNonQuery() => 0;
    public override object? ExecuteScalar() => null;
    public override void Prepare() { }
    protected override DbParameter CreateDbParameter() => new FakeDbParameter();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
}
