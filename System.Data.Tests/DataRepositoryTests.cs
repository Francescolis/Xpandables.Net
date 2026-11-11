using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Data.Tests;

public sealed class DataRepositoryTests
{
	[Fact]
	public void Constructor_Should_Throw_For_Null_ConnectionScope()
	{
		Assert.Throws<ArgumentNullException>(() =>
			new DataRepository<RepoEntity>((IDataConnectionScope)null!, CreateSqlServiceAccessor()));
	}

	[Fact]
	public void Constructor_Should_Throw_For_Null_SqlService()
	{
		using var scope = new DataConnectionScope(new FakeRepoConnection(), SqlDialect.SqlServer);

		Assert.Throws<ArgumentNullException>(() =>
			new DataRepository<RepoEntity>(scope, null!));
	}

	[Fact]
	public async Task QueryAsync_Should_Return_Empty_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		var results = new List<RepoEntity>();
		await foreach (RepoEntity? item in repo.QueryAsync(DataQuery.For<RepoEntity>().Build()))
		{
			results.Add(item);
		}

		Assert.Empty(results);
	}

	[Fact]
	public async Task QuerySingleOrDefaultAsync_Should_Return_Default_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		RepoEntity? result = await repo.QuerySingleOrDefaultAsync(DataQuery.For<RepoEntity>().Build());

		Assert.Null(result);
	}

	[Fact]
	public async Task QueryFirstOrDefaultAsync_Should_Return_Default_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		RepoEntity? result = await repo.QueryFirstOrDefaultAsync(DataQuery.For<RepoEntity>().Build());

		Assert.Null(result);
	}

	[Fact]
	public async Task QueryFirstAsync_Should_Throw_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			repo.QueryFirstAsync(DataQuery.For<RepoEntity>().Build()));
	}

	[Fact]
	public async Task QuerySingleAsync_Should_Throw_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			repo.QuerySingleAsync(DataQuery.For<RepoEntity>().Build()));
	}

	[Fact]
	public async Task CountAsync_Should_Return_Zero_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithScalarReader(0);

		long count = await repo.CountAsync(DataQuery.For<RepoEntity>().Build());

		Assert.Equal(0, count);
	}

	[Fact]
	public async Task ExistsAsync_Should_Return_False_For_No_Data()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithScalarReader(0);

		bool exists = await repo.ExistsAsync(DataQuery.For<RepoEntity>().Build());

		Assert.False(exists);
	}

	[Fact]
	public async Task ExistsAsync_Should_Return_True_When_Data_Exists()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithScalarReader(1);

		bool exists = await repo.ExistsAsync(DataQuery.For<RepoEntity>().Build());

		Assert.True(exists);
	}

	[Fact]
	public async Task ExecuteAsync_Should_Return_Affected_Rows()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithNonQuery(3);

		int rows = await repo.ExecuteAsync("UPDATE Test SET Name = 'x'");

		Assert.Equal(3, rows);
	}

	[Fact]
	public async Task QueryMultipleAsync_SkipsResultSetsWithoutColumns()
	{
		// A set without columns before, and a status set after (as MySQL sends): neither is a result set to read.
		var data = new DataSet();
		_ = data.Tables.Add("lead");
		DataTable values = data.Tables.Add("values");
		_ = values.Columns.Add("Value", typeof(long));
		_ = values.Rows.Add(7L);
		_ = values.Rows.Add(8L);
		_ = data.Tables.Add("status");

		var connection = new FakeRepoConnection();
		connection.SetNextReader(data.CreateDataReader());
		var repo = new DataRepository<RepoEntity>(new DataConnectionScope(connection, SqlDialect.SqlServer), CreateSqlServiceAccessor());

		await using DataResultSets sets = await repo.QueryMultipleAsync(DataCommand.Text("EXEC x"));

		Assert.Equal([7L, 8L], await sets.ReadAsync(static reader => reader.GetInt64(0)));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.ReadAsync(static reader => reader.GetInt64(0)));
		DataCommandResult result = await sets.CompleteAsync();
		Assert.NotNull(result);
	}

	[Fact]
	public async Task ExecuteAsync_Command_ReadsOutputsByIndex_AndDbNullAsNull()
	{
		var connection = new FakeRepoConnection();
		connection.SetNextNonQuery(-1, parameters =>
		{
			parameters[0].Value = DBNull.Value;   // the input stays the input
			parameters[1].Value = 42L;
			parameters[2].Value = DBNull.Value;
			parameters[3].Value = 7;
		});
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());

		DataCommandResult result = await repo.ExecuteAsync(DataCommand.Procedure(
			"dbo.Run",
			new SqlParameter { Name = "@in", Value = 1 },
			new SqlParameter { Name = "@total", Direction = ParameterDirection.Output, Type = typeof(long) },
			new SqlParameter { Name = "note", Direction = ParameterDirection.Output, Type = typeof(string) },
			new SqlParameter { Name = "rc", Direction = ParameterDirection.ReturnValue, Type = typeof(int) }));

		Assert.Equal(-1, result.RowsAffected);
		Assert.Equal(42L, result.GetOutput<long>("total"));
		Assert.Null(result.GetOutput<string>("@note"));
		Assert.Equal(7, result.GetOutput<int>("RC"));
		_ = Assert.Throws<ArgumentException>(() => result.GetOutput<int>("in"));
		Assert.Equal(CommandType.StoredProcedure, connection.CreatedCommands[^1].CommandType);
	}

	[Fact]
	public async Task ExecuteAsync_Should_Throw_For_Null_Sql()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithNonQuery(0);

		await Assert.ThrowsAsync<ArgumentNullException>(() => repo.ExecuteAsync((string)null!));
		await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteAsync(""));
		await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteAsync("   "));
	}

	[Fact]
	public async Task QueryRawAsync_With_Sql_Should_Return_Results()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithReader<RepoEntity>(new[] { "Id", "Name" }, [new object[] { 1, "Raw" }]);

		var results = new List<RepoEntity>();
		await foreach (RepoEntity item in repo.QueryRawAsync<RepoEntity>("SELECT * FROM Test"))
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
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithReader<RepoEntity>(new[] { "Id", "Name" }, [new object[] { 2, "Mapped" }]);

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
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		repo.Dispose();
		repo.Dispose();
	}

	[Fact]
	public async Task DisposeAsync_Should_Be_Idempotent()
	{
		(DataRepository<RepoEntity>? repo, FakeRepoConnection? connection) = CreateRepoWithEmptyReader();

		await repo.DisposeAsync();
		await repo.DisposeAsync();
	}

	[Fact] // a custom IDataSqlBuilder need not repeat the check: the repository refuses the query before building it
	public async Task UpdateAndDelete_WithALimitedQuery_AreRefusedBeforeTheBuilder()
	{
		using var scope = new DataConnectionScope(new FakeRepoConnection(), SqlDialect.SqlServer);
		IDataSqlBuilder unguarded = DispatchProxy.Create<IDataSqlBuilder, UnreachableBuilder>();
		using var repository = new DataRepository<RepoEntity>(scope, new DataSqlServiceAccessor(unguarded, new DataSqlMapper()));
		DataQuery<RepoEntity, RepoEntity> limited = DataQuery.For<RepoEntity>().Take(1).Build();

		await Assert.ThrowsAsync<NotSupportedException>(() => repository.DeleteAsync(limited));
		await Assert.ThrowsAsync<NotSupportedException>(() =>
			repository.UpdateAsync(limited, DataUpdater.For<RepoEntity>().SetProperty(e => e.Name, "x")));
	}

	[SuppressMessage("Design", "CA1852:Seal internal types", Justification = "DispatchProxy needs a derivable type.")]
	public class UnreachableBuilder : DispatchProxy
	{
		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
			throw new InvalidProgramException($"The SQL builder was reached: {targetMethod?.Name}.");
	}

	[Fact]
	public void Func_Constructor_Should_Throw_For_Null_Factory()
	{
		Assert.Throws<ArgumentNullException>(() =>
			new DataRepository<RepoEntity>((Func<IDataConnectionScope>)null!, CreateSqlServiceAccessor()));
	}

	[Fact]
	public void Func_Constructor_Should_Invoke_Factory_Once()
	{
		int calls = 0;
		var scope = new TrackingConnectionScope();

		using var repo = new DataRepository<RepoEntity>(
			() => { calls++; return scope; },
			CreateSqlServiceAccessor());

		Assert.Equal(1, calls);
	}

	[Fact]
	public void Dispose_Should_Release_Owned_Scope()
	{
		var scope = new TrackingConnectionScope();
		var repo = new DataRepository<RepoEntity>(() => scope, CreateSqlServiceAccessor());

		repo.Dispose();

		Assert.Equal(1, scope.DisposeCount);
	}

	[Fact]
	public async Task DisposeAsync_Should_Release_Owned_Scope()
	{
		var scope = new TrackingConnectionScope();
		var repo = new DataRepository<RepoEntity>(() => scope, CreateSqlServiceAccessor());

		await repo.DisposeAsync();

		Assert.Equal(1, scope.AsyncDisposeCount);
	}

	[Fact]
	public void Dispose_Owned_Scope_Should_Be_Idempotent()
	{
		var scope = new TrackingConnectionScope();
		var repo = new DataRepository<RepoEntity>(() => scope, CreateSqlServiceAccessor());

		repo.Dispose();
		repo.Dispose();

		Assert.Equal(1, scope.DisposeCount);
	}

	[Fact]
	public void Dispose_Should_Not_Release_Shared_Scope()
	{
		var scope = new TrackingConnectionScope();
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());

		repo.Dispose();

		Assert.Equal(0, scope.DisposeCount);
		Assert.Equal(0, scope.AsyncDisposeCount);
	}

	[Fact]
	public async Task DisposeAsync_Should_Not_Release_Shared_Scope()
	{
		var scope = new TrackingConnectionScope();
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());

		await repo.DisposeAsync();

		Assert.Equal(0, scope.DisposeCount);
		Assert.Equal(0, scope.AsyncDisposeCount);
	}

	private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithEmptyReader()
	{
		var connection = new FakeRepoConnection();
		var table = new System.Data.DataTable();
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Name", typeof(string));
		DataTableReader reader = table.CreateDataReader();

		connection.SetNextReader(reader);
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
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
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
		return (repo, connection);
	}

	private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithScalarReader(object? scalarValue)
	{
		var connection = new FakeRepoConnection();
		connection.SetNextScalar(scalarValue);
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
		return (repo, connection);
	}

	private static (DataRepository<RepoEntity>, FakeRepoConnection) CreateRepoWithNonQuery(int affectedRows)
	{
		var connection = new FakeRepoConnection();
		connection.SetNextNonQuery(affectedRows);
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		var repo = new DataRepository<RepoEntity>(scope, CreateSqlServiceAccessor());
		return (repo, connection);
	}

	private static IDataSqlServiceAccessor CreateSqlServiceAccessor()
		=> new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper());
}

[DataRecord]
public sealed class RepoEntity
{
	public int Id { get; set; }
	public string? Name { get; set; }
}

/// <summary>
/// An <see cref="IDataConnectionScope"/> that records how many times it was disposed, used to assert
/// which constructor path takes ownership of the scope.
/// </summary>
public sealed class TrackingConnectionScope : IDataConnectionScope
{
	public int DisposeCount { get; private set; }
	public int AsyncDisposeCount { get; private set; }

	public DbConnection Connection => throw new NotSupportedException();
	public SqlDialect Dialect => SqlDialect.SqlServer;
	public SqlDialectDefinition Definition => SqlDialectDefinition.SqlServer;
	public IDataTransaction? CurrentTransaction => null;
	public bool HasActiveTransaction => false;

	public Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
		CancellationToken cancellationToken = default) => throw new NotSupportedException();

	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted) =>
		throw new NotSupportedException();

	public DbCommand CreateCommand() => throw new NotSupportedException();
	public DbCommand CreateCommand(SqlQueryResult queryResult) => throw new NotSupportedException();

	public void Dispose() => DisposeCount++;

	public ValueTask DisposeAsync()
	{
		AsyncDisposeCount++;
		return ValueTask.CompletedTask;
	}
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

	public void SetNextFailure(Exception exception) => _behaviors.Enqueue(_ => throw exception);

	public void SetNextNonQuery(int rows)
	{
		_behaviors.Enqueue(cmd =>
		{
			cmd.Connection = this;
			return rows;
		});
	}

	/// <summary>A non-query that, like a provider, fills the parameters' values once it has run.</summary>
	public void SetNextNonQuery(int rows, Action<DbParameterCollection> fillParameters)
	{
		_behaviors.Enqueue(cmd =>
		{
			cmd.Connection = this;
			fillParameters(cmd.Parameters);
			return rows;
		});
	}

	[AllowNull]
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

	/// <summary>
	/// The values of every parameter applied to a command this connection executed, in order.
	/// </summary>
	public List<object?> ExecutedParameterValues { get; } = [];

	/// <summary>Every command this connection created.</summary>
	public List<FakeRepoCommand> CreatedCommands { get; } = [];

	protected override DbCommand CreateDbCommand()
	{
		Func<DbCommand, object?>? behavior = _behaviors.Count > 0 ? _behaviors.Dequeue() : null;
		var created = new FakeRepoCommand(this, behavior is null ? null : command =>
		{
			foreach (DbParameter parameter in command.Parameters)
			{
				ExecutedParameterValues.Add(parameter.Value);
			}

			return behavior(command);
		});
		CreatedCommands.Add(created);
		return created;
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

	public bool IsDisposed { get; private set; }

	protected override void Dispose(bool disposing)
	{
		IsDisposed = true;
		base.Dispose(disposing);
	}

	protected override DbParameter CreateDbParameter() => new FakeDbParameter();

	protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
	{
		var result = _behavior?.Invoke(this);
		return result is DbDataReader reader ? reader : new System.Data.DataTable().CreateDataReader();
	}
}
