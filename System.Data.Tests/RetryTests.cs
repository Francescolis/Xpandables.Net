using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E3: transient failures retried outside a transaction, whole transactions retried by ExecuteInTransactionAsync.</summary>
public sealed class RetryTests
{
	private static readonly IDataSqlServiceAccessor Accessor = new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper());

	/// <summary>SQLite where a missing table, or <see cref="TransientFailure"/>, is transient and had no effect.</summary>
	private sealed class FlakyDialect : SqliteDialect
	{
		public override bool IsTransient(DbException exception) =>
			exception is TransientFailure || exception.Message.Contains("no such table", StringComparison.Ordinal);

		public override bool IsTransientWithoutEffect(DbException exception) => IsTransient(exception);
	}

	/// <summary>SQLite where a missing table, or <see cref="TransientFailure"/>, is transient but may have run, as a lost connection: only reads retry it.</summary>
	internal sealed class LostConnectionDialect : SqliteDialect
	{
		public override bool IsTransient(DbException exception) =>
			exception is TransientFailure || exception.Message.Contains("no such table", StringComparison.Ordinal);
	}

	internal sealed class TransientFailure() : DbException("transient");

	/// <summary>Counts the failures; when told to, creates the missing table, as a database recovering would.</summary>
	private sealed class Recovering(string connectionString, bool recover) : DataCommandInterceptor
	{
		public int Failures { get; private set; }

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Failures++;
			if (recover)
			{
				using var connection = new SqliteConnection(connectionString);
				connection.Open();
				using SqliteCommand create = connection.CreateCommand();
				create.CommandText = "CREATE TABLE IF NOT EXISTS Flakes (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)";
				create.ExecuteNonQuery();
			}

			return ValueTask.CompletedTask;
		}
	}

	private static DataConnectionScope Scope(SharedSqliteDatabase database, int maxRetries = 3, SqlDialectDefinition? dialect = null) =>
		new(new SqliteConnection(database.ConnectionString), dialect ?? new FlakyDialect(),
			new DataConnectionScopeOptions { Retry = { MaxRetries = maxRetries, BaseDelay = TimeSpan.Zero } });

	private static async Task CreateFlakesAsync(SharedSqliteDatabase database)
	{
		await using var connection = new SqliteConnection(database.ConnectionString);
		await connection.OpenAsync();
		await using SqliteCommand create = connection.CreateCommand();
		create.CommandText = "CREATE TABLE Flakes (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)";
		await create.ExecuteNonQueryAsync();
	}

	[Fact]
	public async Task Command_OutsideATransaction_IsRetriedOnATransientFailure()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		Assert.Equal(1, await flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
		Assert.Equal(1, await flakes.CountAsync(DataQuery.For<Flake>().Build()));
	}

	[Fact]
	public async Task Reader_IsRetried_BeforeItsFirstRow()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		Assert.Empty(await flakes.QueryAsync(DataQuery.For<Flake>().Build()).ToListAsync());
		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // E3: after a failure that may have run the statement, a write surfaces the provider's exception
	public async Task Write_AfterAFailureThatMayHaveRun_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database, dialect: new LostConnectionDialect());
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // E3: the same failure on a read is retried
	public async Task Read_AfterAFailureThatMayHaveRun_IsRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database, dialect: new LostConnectionDialect());
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		Assert.Equal(0, await flakes.CountAsync(DataQuery.For<Flake>().Build()));
		Assert.Equal(1, recovering.Failures);
	}

	[Fact]
	public async Task Command_InsideATransaction_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // the connection is closed when the command starts: it enlists in the ambient transaction only as it opens
	public async Task Command_InsideAnAmbientTransaction_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		using var ambient = new Transactions.TransactionScope(Transactions.TransactionScopeAsyncFlowOption.Enabled);
		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact]
	public async Task ExecuteInTransaction_InsideAnAmbientTransaction_RunsOnce()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope, Accessor);
		int attempts = 0;

		using var ambient = new Transactions.TransactionScope(Transactions.TransactionScopeAsyncFlowOption.Enabled);
		await Assert.ThrowsAsync<TransientFailure>(() => unitOfWork.ExecuteInTransactionAsync(0, (_, _) =>
		{
			attempts++;
			return ValueTask.FromException<int>(new TransientFailure());
		}));

		Assert.Equal(1, attempts);
	}

	[Fact] // outside a transaction no savepoint waits: a procedure's connection opens inside the retry loop
	public async Task Procedure_WhoseConnectionFailsToOpen_IsRetried()
	{
		using var database = new SharedSqliteDatabase();
		await CreateFlakesAsync(database);
		var connection = new FailingOpenConnection(database.ConnectionString, failures: 1);
		await using var scope = new DataConnectionScope(connection, new ProcedureDialect(),
			new DataConnectionScopeOptions { Retry = { BaseDelay = TimeSpan.Zero } });
		using var flakes = new DataRepository<Flake>(scope, Accessor);

		DataCommandResult result = await flakes.ExecuteAsync(DataCommand.Procedure("INSERT INTO Flakes (Id, Name) VALUES (1, 'a')"));

		Assert.Equal(1, result.RowsAffected);
		Assert.Equal(2, connection.Opens);
	}

	/// <summary>SQLite under another dialect's name, so that a procedure is accepted; a <see cref="TransientFailure"/> may have run.</summary>
	private sealed class ProcedureDialect : SqliteDialect
	{
		public override SqlDialect Dialect => SqlDialect.PostgreSql;

		public override bool IsTransient(DbException exception) => exception is TransientFailure;
	}

	[Fact] // nothing was sent: the write runs again even after a failure that may have run a statement
	public async Task Write_WhoseConnectionFailsToOpen_IsRetried()
	{
		using var database = new SharedSqliteDatabase();
		await CreateFlakesAsync(database);
		var connection = new FailingOpenConnection(database.ConnectionString, failures: 1);
		await using var scope = new DataConnectionScope(connection, new LostConnectionDialect(),
			new DataConnectionScopeOptions { Retry = { BaseDelay = TimeSpan.Zero } });
		using var flakes = new DataRepository<Flake>(scope, Accessor);

		Assert.Equal(1, await flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));
		Assert.Equal(2, connection.Opens);
	}

	[Fact] // a stream is read once by the provider: the command cannot be sent again
	public async Task Command_WithAOneShotParameter_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		using var payload = new IO.MemoryStream([1, 2, 3]);

		await Assert.ThrowsAsync<SqliteException>(() =>
			flakes.ExecuteAsync("INSERT INTO Flakes (Id, Name) VALUES (1, @p0)", [new SqlParameter { Name = "p0", Value = payload }]));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // a streamed table-valued parameter (records enumerated once) cannot be sent again either
	public async Task Command_WithStreamedRecords_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		IEnumerable<IDataRecord> records = new List<DataTableReader>();

		await Assert.ThrowsAsync<SqliteException>(() =>
			flakes.ExecuteAsync("INSERT INTO Flakes (Id, Name) VALUES (1, @p0)", [new SqlParameter { Name = "p0", Value = records }]));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // queries sent in one DbBatch are retried as a read when the batch fails before it returns its reader
	public async Task SeveralQueries_InABatch_AreRetriedAsARead()
	{
		var connection = new FlakyBatchConnection();
		await using var scope = new DataConnectionScope(connection, new LostConnectionDialect(),
			new DataConnectionScopeOptions { Retry = { MaxRetries = 3, BaseDelay = TimeSpan.Zero } });
		using var flakes = new DataRepository<Flake>(scope, Accessor);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			flakes.QueryAsync(CancellationToken.None, DataQuery.For<Flake>().Build(), DataQuery.For<Flake>().Select(flake => flake.Id)));

		Assert.Equal("second attempt", exception.Message);
		Assert.Equal(2, connection.Executions);
	}

	/// <summary>A connection whose batches fail transiently on the first execution, then with <c>second attempt</c>.</summary>
	private sealed class FlakyBatchConnection : DbConnection
	{
		private ConnectionState _state;

		public int Executions { get; set; }

		[Diagnostics.CodeAnalysis.AllowNull]
		public override string ConnectionString { get; set; } = "";

		public override string Database => "flaky";

		public override string DataSource => "flaky";

		public override string ServerVersion => "1.0";

		public override ConnectionState State => _state;

		public override bool CanCreateBatch => true;

		public override void Open() => _state = ConnectionState.Open;

		public override void Close() => _state = ConnectionState.Closed;

		public override void ChangeDatabase(string databaseName)
		{
		}

		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

		protected override DbCommand CreateDbCommand() => throw new NotSupportedException();

		protected override DbBatch CreateDbBatch() => new FlakyBatch(this);
	}

	private sealed class FlakyBatch(FlakyBatchConnection connection) : DbBatch
	{
		private readonly List<DbBatchCommand> _items = [];

		public override int Timeout { get; set; }

		protected override DbBatchCommandCollection DbBatchCommands => new Commands(_items);

		protected override DbConnection? DbConnection { get; set; }

		protected override DbTransaction? DbTransaction { get; set; }

		protected override DbBatchCommand CreateDbBatchCommand() => new Command();

		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();

		protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
			++connection.Executions == 1
				? Task.FromException<DbDataReader>(new TransientFailure())
				: Task.FromException<DbDataReader>(new InvalidOperationException("second attempt"));

		public override int ExecuteNonQuery() => throw new NotSupportedException();

		public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public override object? ExecuteScalar() => throw new NotSupportedException();

		public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public override void Prepare()
		{
		}

		public override Task PrepareAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

		public override void Cancel()
		{
		}

		private sealed class Command : DbBatchCommand
		{
			[Diagnostics.CodeAnalysis.AllowNull]
			public override string CommandText { get; set; } = "";

			public override CommandType CommandType { get; set; }

			public override int RecordsAffected => 0;

			protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();
		}

		private sealed class Commands(List<DbBatchCommand> items) : DbBatchCommandCollection
		{
			public override int Count => items.Count;

			public override bool IsReadOnly => false;

			public override void Add(DbBatchCommand item) => items.Add(item);

			public override void Clear() => items.Clear();

			public override bool Contains(DbBatchCommand item) => items.Contains(item);

			public override void CopyTo(DbBatchCommand[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

			public override IEnumerator<DbBatchCommand> GetEnumerator() => items.GetEnumerator();

			public override int IndexOf(DbBatchCommand item) => items.IndexOf(item);

			public override void Insert(int index, DbBatchCommand item) => items.Insert(index, item);

			public override bool Remove(DbBatchCommand item) => items.Remove(item);

			public override void RemoveAt(int index) => items.RemoveAt(index);

			protected override DbBatchCommand GetBatchCommand(int index) => items[index];

			protected override void SetBatchCommand(int index, DbBatchCommand batchCommand) => items[index] = batchCommand;
		}
	}

	[Theory]
	[InlineData("ExecuteAsync")]
	[InlineData("QueryRawAsync")]
	[InlineData("UpdateAsync")]
	[InlineData("DeleteAsync")]
	[InlineData("InsertAsync<TIdentity>")]
	public async Task EveryWrite_AfterAFailureThatMayHaveRun_IsNotRetried(string entryPoint)
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database, dialect: new LostConnectionDialect());
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		IDataQuery<Flake, Flake> first = DataQuery.For<Flake>().Where(flake => flake.Id == 1).Build();

		Task write = entryPoint switch
		{
			"ExecuteAsync" => flakes.ExecuteAsync("DELETE FROM Flakes"),
			"QueryRawAsync" => flakes.QueryRawAsync<Flake>("SELECT Id, Name FROM Flakes").ToListAsync().AsTask(),
			"UpdateAsync" => flakes.UpdateAsync(first, DataUpdater.For<Flake>().SetProperty(flake => flake.Name, "b")),
			"DeleteAsync" => flakes.DeleteAsync(first),
			_ => new DataRepository<GeneratedFlake>(scope, Accessor, recovering).InsertAsync<long>(new GeneratedFlake { Name = "a" }),
		};

		await Assert.ThrowsAsync<SqliteException>(() => write);
		Assert.Equal(1, recovering.Failures);
	}

	[Fact] // Microsoft.Data.Sqlite has no DbBatch: each query runs alone and is retried as a read
	public async Task SeveralQueries_WithoutABatch_AreRetriedOneByOne()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using DataConnectionScope scope = Scope(database, dialect: new LostConnectionDialect());
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		IDataQuery<Flake, Flake> all = DataQuery.For<Flake>().Build();
		IDataQuery<Flake, int> ids = DataQuery.For<Flake>().Select(flake => flake.Id);

		Assert.False(scope.Connection.CanCreateBatch);
		DataResults results = await flakes.QueryAsync(CancellationToken.None, all, ids);

		Assert.Equal(1, recovering.Failures);
		Assert.Empty(results.Of(all));
	}

	[Fact]
	public async Task RetriesDisabled_RunOnce()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: true);
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), new FlakyDialect(),
			new DataConnectionScopeOptions { Retry = { Enabled = false, BaseDelay = TimeSpan.Zero } });
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));
		Assert.Equal(1, recovering.Failures);
	}

	[Fact]
	public async Task Delays_WaitOnTheOptionsClock_DoublingWithJitter()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		var clock = new ManualTimeProvider();
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), new FlakyDialect(),
			new DataConnectionScopeOptions { Retry = { MaxRetries = 2, BaseDelay = TimeSpan.FromSeconds(1) }, TimeProvider = clock });
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		Task<int> insert = flakes.InsertAsync(new Flake { Id = 1, Name = "a" });
		await clock.WaitForTimersAsync(1);
		Assert.False(insert.IsCompleted);
		Assert.Equal(1, recovering.Failures);
		Assert.InRange(clock.Delays[0], TimeSpan.FromSeconds(0.8), TimeSpan.FromSeconds(1.2));

		clock.Fire();
		await clock.WaitForTimersAsync(2);
		Assert.Equal(2, recovering.Failures);
		Assert.InRange(clock.Delays[1], TimeSpan.FromSeconds(1.6), TimeSpan.FromSeconds(2.4));

		clock.Fire();
		await Assert.ThrowsAsync<SqliteException>(() => insert);
		Assert.Equal(3, recovering.Failures);
	}

	[Fact]
	public async Task Delay_IsCapped_AndCancellable()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		var clock = new ManualTimeProvider();
		await using var scope = new DataConnectionScope(new SqliteConnection(database.ConnectionString), new FlakyDialect(),
			new DataConnectionScopeOptions { Retry = { BaseDelay = TimeSpan.FromDays(100) }, TimeProvider = clock });
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		using var cancellation = new CancellationTokenSource();

		Task<int> insert = flakes.InsertAsync(new Flake { Id = 1, Name = "a" }, cancellation.Token);
		await clock.WaitForTimersAsync(1);
		Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), clock.Delays[0]);

		await cancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => insert);
		Assert.Equal(1, recovering.Failures);
	}

	[Fact]
	public async Task ConfigureRetry_AndTheContainerClock_ReachTheScopes()
	{
		using var database = new SharedSqliteDatabase();
		var clock = new ManualTimeProvider();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = $"{database.ConnectionString};Provider=Microsoft.Data.Sqlite" })
			.Build();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddSingleton<TimeProvider>(clock);
		services.AddXDataConnectionScopeFactoryProvider();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).UseSqlDialect(new FlakyDialect())
			.ConfigureRetry(retry => { retry.MaxRetries = 1; retry.BaseDelay = TimeSpan.FromSeconds(1); }).AddRepository<Flake>());
		services.AddXData("named", data => data.UseConnectionStringName("Db").ConfigureRetry(retry => retry.MaxRetries = 7));
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope serviceScope = provider.CreateAsyncScope();

		IDataRepository<Flake> flakes = serviceScope.ServiceProvider.GetRequiredService<IDataRepository<Flake>>();
		Task<int> insert = flakes.InsertAsync(new Flake { Id = 1, Name = "a" });
		await clock.WaitForTimersAsync(1);
		clock.Fire();
		await Assert.ThrowsAsync<SqliteException>(() => insert);
		Assert.Single(clock.Delays);

		DataConnectionScopeOptions named = provider.GetRequiredService<IOptionsMonitor<DataConnectionScopeOptions>>().Get("Db");
		Assert.Equal(7, named.Retry.MaxRetries);
		Assert.Same(clock, named.TimeProvider);
		Assert.Same(clock, provider.GetRequiredService<IOptionsMonitor<DataConnectionScopeOptions>>().Get("Unconfigured").TimeProvider);
	}

	[Fact]
	public async Task ExecuteInTransaction_RetriesAFailedBegin()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		var unitOfWork = new FailingBeginUnitOfWork(scope);

		int result = await ((IDataUnitOfWork)unitOfWork).ExecuteInTransactionAsync(0, (_, _) => ValueTask.FromResult(42));

		Assert.Equal(42, result);
		Assert.Equal(2, unitOfWork.Begun);
	}

	[Fact]
	public async Task MaxRetries_IsHonoured()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		await using DataConnectionScope scope = Scope(database, maxRetries: 2);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(3, recovering.Failures);
	}

	[Fact]
	public async Task NonTransientFailure_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		await using DataConnectionScope scope = Scope(database, dialect: SqlDialectDefinition.Sqlite);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);

		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
	}

	[Fact]
	public async Task ExecuteInTransaction_RetriesTheWholeWork_InANewTransaction()
	{
		using var database = new SharedSqliteDatabase();
		await CreateFlakesAsync(database);
		await using DataConnectionScope scope = Scope(database);
		IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope, Accessor);
		int attempts = 0;

		int result = await unitOfWork.ExecuteInTransactionAsync<IDataUnitOfWork, int>(unitOfWork, async (work, token) =>
		{
			attempts++;
			await work.GetRepository<Flake>().InsertAsync(new Flake { Id = attempts, Name = "a" }, token);
			return attempts == 1 ? throw new TransientFailure() : attempts;
		});

		Assert.Equal(2, result);
		IDataRepository<Flake> flakes = unitOfWork.GetRepository<Flake>();
		Assert.Equal([2], (await flakes.QueryAsync(DataQuery.For<Flake>().Select(flake => flake.Id)).ToListAsync()));
	}

	[Fact]
	public async Task ExecuteInTransaction_InsideAnActiveTransaction_RunsOnce()
	{
		using var database = new SharedSqliteDatabase();
		await CreateFlakesAsync(database);
		await using DataConnectionScope scope = Scope(database);
		IDataUnitOfWork unitOfWork = new DataUnitOfWork(scope, Accessor);
		int attempts = 0;

		await using IDataTransaction outer = await unitOfWork.BeginTransactionAsync();
		await Assert.ThrowsAsync<TransientFailure>(() => unitOfWork.ExecuteInTransactionAsync(0, (_, _) =>
		{
			attempts++;
			return ValueTask.FromException<int>(new TransientFailure());
		}));

		Assert.Equal(1, attempts);
	}

	[Fact]
	public async Task ExecuteInTransaction_CommitOutcomeUnknown_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		await using DataConnectionScope scope = Scope(database);
		var unitOfWork = new FailingCommitUnitOfWork(scope);

		await Assert.ThrowsAsync<DataCommitOutcomeUnknownException>(() =>
			((IDataUnitOfWork)unitOfWork).ExecuteInTransactionAsync(0, (_, _) => ValueTask.FromResult(1)));

		Assert.Equal(1, unitOfWork.Begun);
	}

	[Fact]
	public void SqlServer_ReadsTheErrorNumber_AndKeepsTimeoutsOut()
	{
		ProviderFailure deadlock = Failure("deadlock", ("HelpLink.EvtID", "1205"));
		ProviderFailure timeout = Failure("timeout", ("HelpLink.EvtID", "-2"));

		Assert.Equal("1205", SqlDialectDefinition.SqlServer.GetErrorCode(deadlock));
		Assert.True(SqlDialectDefinition.SqlServer.IsTransient(deadlock));
		Assert.True(SqlDialectDefinition.SqlServer.IsTransientWithoutEffect(deadlock));
		Assert.False(SqlDialectDefinition.SqlServer.IsTransient(timeout));
	}

	[Theory]
	[InlineData("1205", true, true)]
	[InlineData("3960", true, true)]
	[InlineData("40501", true, true)]
	[InlineData("40613", true, true)]
	[InlineData("4060", true, false)]
	[InlineData("40197", true, false)]
	[InlineData("10054", true, false)]
	[InlineData("233", true, false)]
	[InlineData("64", true, false)]
	[InlineData("10053", true, false)]
	[InlineData("10060", true, false)]
	[InlineData("2627", false, false)]
	public void SqlServer_Classifies(string number, bool transient, bool withoutEffect)
	{
		ProviderFailure failure = Failure("failure", ("HelpLink.EvtID", number));

		Assert.Equal((transient, withoutEffect),
			(SqlDialectDefinition.SqlServer.IsTransient(failure), SqlDialectDefinition.SqlServer.IsTransientWithoutEffect(failure)));
	}

	[Theory]
	[InlineData("40001", true, true)]
	[InlineData("40P01", true, true)]
	[InlineData("57P03", true, true)]
	[InlineData("08006", true, false)]
	[InlineData("57P01", true, false)]
	[InlineData("23505", false, false)]
	public void PostgreSql_ReadsTheSqlState(string state, bool transient, bool withoutEffect)
	{
		var failure = new ProviderFailure("failure", state);

		Assert.Equal(state, SqlDialectDefinition.PostgreSql.GetErrorCode(failure));
		Assert.Equal(transient, SqlDialectDefinition.PostgreSql.IsTransient(failure));
		Assert.Equal(withoutEffect, SqlDialectDefinition.PostgreSql.IsTransientWithoutEffect(failure));
	}

	[Theory]
	[InlineData(1213, true, true)]
	[InlineData(1205, true, true)]
	[InlineData(2006, true, false)]
	[InlineData(2013, true, false)]
	[InlineData(1062, false, false)]
	public void MySql_ReadsTheServerErrorCode(int number, bool transient, bool withoutEffect)
	{
		ProviderFailure failure = Failure("failure", ("Server Error Code", number));

		Assert.Equal(number.ToString(Globalization.CultureInfo.InvariantCulture), SqlDialectDefinition.MySql.GetErrorCode(failure));
		Assert.Equal(transient, SqlDialectDefinition.MySql.IsTransient(failure));
		Assert.Equal(withoutEffect, SqlDialectDefinition.MySql.IsTransientWithoutEffect(failure));
	}

	[Theory]
	[InlineData("ORA-00060: deadlock detected while waiting for resource", "ORA-00060", true, true)]
	[InlineData("ORA-08177: can't serialize access for this transaction", "ORA-08177", true, true)]
	[InlineData("ORA-03113: end-of-file on communication channel", "ORA-03113", true, false)]
	[InlineData("ORA-00001: unique constraint (APP.PK) violated", "ORA-00001", false, false)]
	public void Oracle_ReadsTheCodeFromTheMessage(string message, string code, bool transient, bool withoutEffect)
	{
		Assert.Equal(code, SqlDialectDefinition.Oracle.GetErrorCode(new ProviderFailure(message)));
		Assert.Equal(transient, SqlDialectDefinition.Oracle.IsTransient(new ProviderFailure(message)));
		Assert.Equal(withoutEffect, SqlDialectDefinition.Oracle.IsTransientWithoutEffect(new ProviderFailure(message)));
	}

	[Theory]
	[InlineData("SQLite Error 5: 'database is locked'.", "5", true)]
	[InlineData("SQLite Error 19: 'UNIQUE constraint failed: Flakes.Id'.", "19", false)]
	public void Sqlite_ReadsTheCodeFromTheMessage(string message, string code, bool transient)
	{
		Assert.Equal(code, SqlDialectDefinition.Sqlite.GetErrorCode(new ProviderFailure(message)));
		Assert.Equal(transient, SqlDialectDefinition.Sqlite.IsTransient(new ProviderFailure(message)));
		Assert.Equal(transient, SqlDialectDefinition.Sqlite.IsTransientWithoutEffect(new ProviderFailure(message)));
	}

	private sealed class ProviderFailure(string message, string? sqlState = null) : DbException(message)
	{
		public override string? SqlState => sqlState;
	}

	private static ProviderFailure Failure(string message, (string Key, object Value) data)
	{
		var failure = new ProviderFailure(message);
		failure.Data[data.Key] = data.Value;
		return failure;
	}

	/// <summary>A unit of work whose transactions fail to commit with what looks like a transient failure.</summary>
	private sealed class FailingCommitUnitOfWork(DataConnectionScope scope) : IDataUnitOfWork
	{
		public int Begun { get; private set; }

		public IDataConnectionScope ConnectionScope => scope;

		public IDataTransaction? CurrentTransaction => null;

		public bool HasActiveTransaction => false;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default)
		{
			Begun++;
			return Task.FromResult<IDataTransaction>(new DataTransaction(new FailingCommit()));
		}

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => throw new NotSupportedException();

		public void Dispose()
		{
		}

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class FailingCommit : DbTransaction
	{
		public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

		protected override DbConnection? DbConnection => null;

		public override void Commit() => throw new TransientFailure();

		public override Task CommitAsync(CancellationToken cancellationToken = default) => Task.FromException(new TransientFailure());

		public override void Rollback()
		{
		}
	}

	/// <summary>A unit of work whose first transaction fails to begin with a transient failure, as a reconnect refused would.</summary>
	private sealed class FailingBeginUnitOfWork(DataConnectionScope scope) : IDataUnitOfWork
	{
		public int Begun { get; private set; }

		public IDataConnectionScope ConnectionScope => scope;

		public IDataTransaction? CurrentTransaction => null;

		public bool HasActiveTransaction => false;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default) =>
			++Begun == 1
				? Task.FromException<IDataTransaction>(new TransientFailure())
				: Task.FromResult<IDataTransaction>(new DataTransaction(new CommittingTransaction()));

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => throw new NotSupportedException();

		public void Dispose()
		{
		}

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class CommittingTransaction : DbTransaction
	{
		public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

		protected override DbConnection? DbConnection => null;

		public override void Commit()
		{
		}

		public override void Rollback()
		{
		}
	}

	/// <summary>A SQLite connection whose first opens fail with a transient failure: nothing was sent.</summary>
	internal sealed class FailingOpenConnection(string connectionString, int failures) : DbConnection
	{
		private readonly SqliteConnection _inner = new(connectionString);
		private int _failures = failures;

		public int Opens { get; private set; }

		[Diagnostics.CodeAnalysis.AllowNull]
		public override string ConnectionString
		{
			get => _inner.ConnectionString;
			set => _inner.ConnectionString = value;
		}

		public override string Database => _inner.Database;

		public override string DataSource => _inner.DataSource;

		public override string ServerVersion => _inner.ServerVersion;

		public override ConnectionState State => _inner.State;

		public override void ChangeDatabase(string databaseName) => _inner.ChangeDatabase(databaseName);

		public override void Close() => _inner.Close();

		public override void Open()
		{
			Opens++;
			if (_failures-- > 0)
			{
				throw new TransientFailure();
			}

			_inner.Open();
		}

		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => _inner.BeginTransaction(isolationLevel);

		protected override DbCommand CreateDbCommand() => new ProcedureAsTextCommand(_inner.CreateCommand());

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				_inner.Dispose();
			}

			base.Dispose(disposing);
		}
	}

	/// <summary>A SQLite command that runs a procedure's "name" as SQL text: SQLite has no procedures.</summary>
	private sealed class ProcedureAsTextCommand(SqliteCommand inner) : DbCommand
	{
		[Diagnostics.CodeAnalysis.AllowNull]
		public override string CommandText
		{
			get => inner.CommandText;
			set => inner.CommandText = value;
		}

		public override int CommandTimeout
		{
			get => inner.CommandTimeout;
			set => inner.CommandTimeout = value;
		}

		public override CommandType CommandType { get; set; } = CommandType.Text;

		public override bool DesignTimeVisible { get; set; }

		public override UpdateRowSource UpdatedRowSource { get; set; }

		protected override DbConnection? DbConnection
		{
			get => inner.Connection;
			set => inner.Connection = (SqliteConnection?)value;
		}

		protected override DbParameterCollection DbParameterCollection => inner.Parameters;

		protected override DbTransaction? DbTransaction
		{
			get => inner.Transaction;
			set => inner.Transaction = (SqliteTransaction?)value;
		}

		public override void Cancel() => inner.Cancel();

		public override int ExecuteNonQuery() => inner.ExecuteNonQuery();

		public override object? ExecuteScalar() => inner.ExecuteScalar();

		public override void Prepare() => inner.Prepare();

		protected override DbParameter CreateDbParameter() => inner.CreateParameter();

		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => inner.ExecuteReader(behavior);

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}

			base.Dispose(disposing);
		}
	}

	/// <summary>A clock whose timers fire only when told to; it records each delay asked for.</summary>
	private sealed class ManualTimeProvider : TimeProvider
	{
		private readonly List<ManualTimer> _pending = [];

		public List<TimeSpan> Delays { get; } = [];

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var timer = new ManualTimer(this, callback, state);
			lock (_pending)
			{
				Delays.Add(dueTime);
				_pending.Add(timer);
			}

			return timer;
		}

		public async Task WaitForTimersAsync(int count)
		{
			for (int spin = 0; spin < 500; spin++)
			{
				lock (_pending)
				{
					if (Delays.Count >= count)
					{
						return;
					}
				}

				await Task.Delay(10);
			}

			throw new TimeoutException($"{count} timers were expected, {Delays.Count} were created.");
		}

		public void Fire()
		{
			ManualTimer[] due;
			lock (_pending)
			{
				due = [.. _pending];
				_pending.Clear();
			}

			foreach (ManualTimer timer in due)
			{
				timer.Callback(timer.State);
			}
		}

		private void Remove(ManualTimer timer)
		{
			lock (_pending)
			{
				_ = _pending.Remove(timer);
			}
		}

		private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
		{
			public TimerCallback Callback => callback;

			public object? State => state;

			public bool Change(TimeSpan dueTime, TimeSpan period) => true;

			public void Dispose() => owner.Remove(this);

			public ValueTask DisposeAsync()
			{
				owner.Remove(this);
				return ValueTask.CompletedTask;
			}
		}
	}
}

[Table("Flakes")]
[DataRecord]
public sealed class Flake
{
	[Key]
	public int Id { get; set; }

	public string Name { get; set; } = "";
}

[Table("Flakes")]
[DataRecord]
public sealed class GeneratedFlake
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public long Id { get; set; }

	public string Name { get; set; } = "";
}
