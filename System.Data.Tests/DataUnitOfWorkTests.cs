using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

public sealed class DataUnitOfWorkTests
{
	[Fact]
	public void Constructor_Should_Throw_For_Null_ConnectionScopeFactory()
	{
		var sqlAccessor = new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper());

		Assert.Throws<ArgumentNullException>((Action)(() => new DataUnitOfWork((IDataConnectionScopeFactory)null!, sqlAccessor)));
		Assert.Throws<ArgumentNullException>((Action)(() => new DataUnitOfWork((IDataConnectionScope)null!, sqlAccessor)));
	}

	[Fact]
	public void Constructor_Should_Throw_For_Null_SqlServiceAccessor()
	{
		var scopeFactory = new UoWScopeFactory();

		Assert.Throws<ArgumentNullException>((Action)(() => new DataUnitOfWork(scopeFactory, null!)));
	}

	[Fact]
	public void ConnectionScope_Should_Return_Scope()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		Assert.NotNull(uow.ConnectionScope);
	}

	[Fact]
	public void CurrentTransaction_Should_Be_Null_Initially()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		Assert.Null(uow.CurrentTransaction);
	}

	[Fact]
	public void HasActiveTransaction_Should_Be_False_Initially()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		Assert.False(uow.HasActiveTransaction);
	}

	[Fact]
	public void GetRepository_Should_Return_Repository()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		IDataRepository<UoWEntity> repo = uow.GetRepository<UoWEntity>();

		Assert.NotNull(repo);
		Assert.IsType<DataRepository<UoWEntity>>(repo);
	}

	[Fact]
	public void GetRepository_Should_Cache_Repository()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		IDataRepository<UoWEntity> repo1 = uow.GetRepository<UoWEntity>();
		IDataRepository<UoWEntity> repo2 = uow.GetRepository<UoWEntity>();

		Assert.Same(repo1, repo2);
	}

	[Fact]
	public void BeginTransaction_Should_Return_Transaction()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		uow.ConnectionScope.EnsureOpen();

		using IDataTransaction transaction = uow.BeginTransaction();

		Assert.NotNull(transaction);
		Assert.True(uow.HasActiveTransaction);
		Assert.Same(transaction, uow.CurrentTransaction);
	}

	[Fact]
	public async Task BeginTransactionAsync_Should_Return_Transaction()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		await uow.ConnectionScope.EnsureOpenAsync();

		await using IDataTransaction transaction = await uow.BeginTransactionAsync();

		Assert.NotNull(transaction);
		Assert.True(uow.HasActiveTransaction);
	}

	[Fact]
	public void Dispose_Should_Dispose_Scope()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		IDataConnectionScope scope = uow.ConnectionScope;

		uow.Dispose();

		Assert.Throws<ObjectDisposedException>(() => scope.Connection);
	}

	[Fact]
	public void Dispose_Should_Be_Idempotent()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		uow.Dispose();
		uow.Dispose();
	}

	[Fact]
	public async Task DisposeAsync_Should_Be_Idempotent()
	{
		DataUnitOfWork uow = CreateUnitOfWork();

		await uow.DisposeAsync();
		await uow.DisposeAsync();
	}

	[Fact]
	public void ConnectionScope_Should_Throw_After_Dispose()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		uow.Dispose();

		Assert.Throws<ObjectDisposedException>(() => uow.ConnectionScope);
	}

	[Fact]
	public void BeginTransaction_Should_Throw_After_Dispose()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		uow.Dispose();

		Assert.Throws<ObjectDisposedException>(() => uow.BeginTransaction());
	}

	[Fact]
	public void GetRepository_Should_Throw_After_Dispose()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		uow.Dispose();

		Assert.Throws<ObjectDisposedException>(() => uow.GetRepository<UoWEntity>());
	}

	[Fact]
	public void HasActiveTransaction_Should_Throw_After_Dispose()
	{
		DataUnitOfWork uow = CreateUnitOfWork();
		uow.Dispose();

		Assert.Throws<ObjectDisposedException>(() => uow.HasActiveTransaction);
	}

	[Fact]
	public async Task DisposeAsync_RunsTheDerivedSynchronousDisposal_WithoutManagedResources()
	{
		var uow = new RecordingUnitOfWork();

		await uow.DisposeAsync();

		Assert.Equal([false], uow.Disposing);
	}

	private sealed class RecordingUnitOfWork() : DataUnitOfWork(
		new UoWScopeFactory(), new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()))
	{
		public List<bool> Disposing { get; } = [];

		protected override void Dispose(bool disposing)
		{
			Disposing.Add(disposing);
			base.Dispose(disposing);
		}
	}

	private static DataUnitOfWork CreateUnitOfWork()
	{
		var scopeFactory = new UoWScopeFactory();
		var sqlAccessor = new DataSqlServiceAccessor(
			new MsDataSqlBuilder(),
			new DataSqlMapper());
		return new DataUnitOfWork(scopeFactory, sqlAccessor);
	}
}

public sealed class UoWEntity
{
	public int Id { get; set; }
	public string? Name { get; set; }
}

public sealed class UoWScopeFactory : IDataConnectionScopeFactory
{
	public Task<IDataConnectionScope> CreateScopeAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult<IDataConnectionScope>(new DataConnectionScope(new UoWConnection(), SqlDialect.SqlServer));

	public Task<IDataConnectionScope> CreateOpenScopeAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult<IDataConnectionScope>(new DataConnectionScope(new UoWConnection(), SqlDialect.SqlServer));

	public IDataConnectionScope CreateScope()
		=> new DataConnectionScope(new UoWConnection(), SqlDialect.SqlServer);

	public IDataConnectionScope CreateOpenScope()
		=> new DataConnectionScope(new UoWConnection(), SqlDialect.SqlServer);
}

public sealed class UoWConnection : DbConnection
{
	[AllowNull]
	public override string ConnectionString { get; set; } = "Data Source=:memory:";
	public override string Database => "test";
	public override string DataSource => ":memory:";
	public override string ServerVersion => "1.0";
	private ConnectionState _state;

	public override ConnectionState State => _state;

	public override void Open() => _state = ConnectionState.Open;
	public override void Close() => _state = ConnectionState.Closed;
	public override void ChangeDatabase(string databaseName) { }

	protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction();
	protected override DbCommand CreateDbCommand() => new FakeRepoCommandForUoW(this, null);

	protected override void Dispose(bool disposing)
	{
		if (disposing)
			_state = ConnectionState.Closed;
		base.Dispose(disposing);
	}
}

public sealed class FakeRepoCommandForUoW : DbCommand
{
	private readonly UoWConnection _connection;

	public FakeRepoCommandForUoW(UoWConnection connection, object? _)
	{
		_connection = connection;
	}

	[AllowNull]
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
	protected override DbParameterCollection DbParameterCollection => new FakeDbParameterCollection([]);

	public override void Cancel() { }
	public override int ExecuteNonQuery() => 0;
	public override object? ExecuteScalar() => 0;
	public override void Prepare() { }
	protected override DbParameter CreateDbParameter() => new FakeDbParameter();
	protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => new System.Data.DataTable().CreateDataReader();
}
