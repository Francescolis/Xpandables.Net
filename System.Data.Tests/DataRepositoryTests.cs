using System.Data.Common;

namespace System.Data.Tests;

public sealed class DataRepositoryTests
{
    [Fact]
    public void Constructor_Should_Throw_For_Null_ConnectionScope()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new DataRepository<RepoEntity>(null!, CreateSqlServiceAccessor()));
    }

    [Fact]
    public void Constructor_Should_Throw_For_Null_SqlService()
    {
        using var scope = new DataConnectionScope(new FakeRepoConnection());

        Assert.Throws<NullReferenceException>(() =>
            new DataRepository<RepoEntity>(scope, null!));
    }

    [Fact]
    public async Task QueryAsync_Should_Return_Empty_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        var results = new List<RepoEntity>();
        await foreach (var item in repo.QueryAsync(DataSpecification.For<RepoEntity>().Build()))
        {
            results.Add(item);
        }

        Assert.Empty(results);
    }

    [Fact]
    public async Task QuerySingleOrDefaultAsync_Should_Return_Default_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        var result = await repo.QuerySingleOrDefaultAsync(DataSpecification.For<RepoEntity>().Build());

        Assert.Null(result);
    }

    [Fact]
    public async Task QueryFirstOrDefaultAsync_Should_Return_Default_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        var result = await repo.QueryFirstOrDefaultAsync(DataSpecification.For<RepoEntity>().Build());

        Assert.Null(result);
    }

    [Fact]
    public async Task QueryFirstAsync_Should_Throw_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repo.QueryFirstAsync(DataSpecification.For<RepoEntity>().Build()));
    }

    [Fact]
    public async Task QuerySingleAsync_Should_Throw_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repo.QuerySingleAsync(DataSpecification.For<RepoEntity>().Build()));
    }

    [Fact]
    public async Task CountAsync_Should_Return_Zero_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithScalarReader(0);

        long count = await repo.CountAsync(DataSpecification.For<RepoEntity>().Build());

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task ExistsAsync_Should_Return_False_For_No_Data()
    {
        var (repo, connection) = CreateRepoWithScalarReader(0);

        bool exists = await repo.ExistsAsync(DataSpecification.For<RepoEntity>().Build());

        Assert.False(exists);
    }

    [Fact]
    public async Task ExistsAsync_Should_Return_True_When_Data_Exists()
    {
        var (repo, connection) = CreateRepoWithScalarReader(1);

        bool exists = await repo.ExistsAsync(DataSpecification.For<RepoEntity>().Build());

        Assert.True(exists);
    }

    [Fact]
    public async Task ExecuteAsync_Should_Return_Affected_Rows()
    {
        var (repo, connection) = CreateRepoWithNonQuery(3);

        int rows = await repo.ExecuteAsync("UPDATE Test SET Name = 'x'");

        Assert.Equal(3, rows);
    }

    [Fact]
    public async Task ExecuteAsync_Should_Throw_For_Null_Sql()
    {
        var (repo, connection) = CreateRepoWithNonQuery(0);

        await Assert.ThrowsAsync<ArgumentNullException>(() => repo.ExecuteAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteAsync(""));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteAsync("   "));
    }

    [Fact]
    public async Task QueryRawAsync_With_Sql_Should_Return_Results()
    {
        var (repo, connection) = CreateRepoWithReader<RepoEntity>(new[] { "Id", "Name" }, [new object[] { 1, "Raw" }]);

        var results = new List<RepoEntity>();
        await foreach (var item in repo.QueryRawAsync<RepoEntity>("SELECT * FROM Test"))
        {
            results.Add(item);
        }

        Assert.Single(results);
        Assert.Equal(1, results[0].Id);
        Assert.Equal("Raw", results[0].Name);
    }

    [Fact]
    public async Task QueryRawAsync_With_Mapper_Should_Use_Mapper()
    {
        var (repo, connection) = CreateRepoWithReader<RepoEntity>(new[] { "Id", "Name" }, [new object[] { 2, "Mapped" }]);

        var results = new List<string>();
        await foreach (var item in repo.QueryRawAsync("SELECT * FROM Test", (DbDataReader r) => r.GetString(1)))
        {
            results.Add(item);
        }

        Assert.Single(results);
        Assert.Equal("Mapped", results[0]);
    }

    [Fact]
    public void Dispose_Should_Be_Idempotent()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        repo.Dispose();
        repo.Dispose();
    }

    [Fact]
    public async Task DisposeAsync_Should_Be_Idempotent()
    {
        var (repo, connection) = CreateRepoWithEmptyReader();

        await repo.DisposeAsync();
        await repo.DisposeAsync();
    }

    private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithEmptyReader()
    {
        var connection = new FakeRepoConnection();
        var table = new System.Data.DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        var reader = table.CreateDataReader();

        connection.SetNextReader(reader);
        var scope = new DataConnectionScope(connection);
        var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
        return (repo, connection);
    }

    private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithReader<T>(string[] columns, object[][] rows)
    {
        var connection = new FakeRepoConnection();
        var table = new System.Data.DataTable();
        foreach (var col in columns)
            table.Columns.Add(col);
        foreach (var row in rows)
            table.Rows.Add(row);

        connection.SetNextReader(table.CreateDataReader());
        var scope = new DataConnectionScope(connection);
        var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
        return (repo, connection);
    }

    private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithScalarReader(object? scalarValue)
    {
        var connection = new FakeRepoConnection();
        connection.SetNextScalar(scalarValue);
        var scope = new DataConnectionScope(connection);
        var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
        return (repo, connection);
    }

    private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithNonQuery(int affectedRows)
    {
        var connection = new FakeRepoConnection();
        connection.SetNextNonQuery(affectedRows);
        var scope = new DataConnectionScope(connection);
        var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
        return (repo, connection);
    }

    private static IDataSqlServiceAccessor CreateSqlServiceAccessor()
        => new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper());
}

public sealed class RepoEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

public sealed class FakeRepoConnection : DbConnection
{
    private ConnectionState _state;
    private bool _isDisposed;
    private readonly Queue<Func<DbCommand, object?>> _behaviors = new();

    public void SetNextReader(DbDataReader reader)
    {
        _behaviors.Enqueue(cmd =>
        {
            cmd.Connection = this;
            return reader;
        });
    }

    public void SetNextScalar(object? scalar)
    {
        _behaviors.Enqueue(cmd =>
        {
            cmd.Connection = this;
            return scalar;
        });
    }

    public void SetNextNonQuery(int rows)
    {
        _behaviors.Enqueue(cmd =>
        {
            cmd.Connection = this;
            return rows;
        });
    }

    public override string ConnectionString { get; set; } = "DataSource=:memory:";
    public override string Database => "test";
    public override string DataSource => ":memory:";
    public override string ServerVersion => "1.0";
    public override ConnectionState State => _state;

    public override void Open()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        _state = ConnectionState.Open;
    }

    public override void Close() => _state = ConnectionState.Closed;
    public override void ChangeDatabase(string databaseName) { }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction();

    protected override DbCommand CreateDbCommand()
    {
        var behavior = _behaviors.Count > 0 ? _behaviors.Dequeue() : null;
        return new FakeRepoCommand(this, behavior);
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _state = ConnectionState.Closed;
        }
        base.Dispose(disposing);
    }
}

public sealed class FakeRepoCommand : DbCommand
{
    private readonly FakeRepoConnection _connection;
    private readonly Func<DbCommand, object?>? _behavior;
    private readonly List<DbParameter> _parameters = [];

    public FakeRepoCommand(FakeRepoConnection connection, Func<DbCommand, object?>? behavior)
    {
        _connection = connection;
        _behavior = behavior;
    }

    public override string CommandText { get; set; } = string.Empty;
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    public override bool DesignTimeVisible { get; set; }
    protected override DbConnection? DbConnection
    {
        get => _connection;
        set { }
    }

    protected override DbTransaction? DbTransaction { get; set; }

    private readonly FakeDbParameterCollection _paramCollection = new([]);
    protected override DbParameterCollection DbParameterCollection => _paramCollection;

    public override void Cancel() { }

    public override int ExecuteNonQuery()
    {
        var result = _behavior?.Invoke(this);
        return result is int i ? i : 0;
    }

    public override object? ExecuteScalar()
    {
        return _behavior?.Invoke(this);
    }

    public override void Prepare() { }

    protected override DbParameter CreateDbParameter() => new FakeDbParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        var result = _behavior?.Invoke(this);
        return result is DbDataReader reader ? reader : new System.Data.DataTable().CreateDataReader();
    }
}
