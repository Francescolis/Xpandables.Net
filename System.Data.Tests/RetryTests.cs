using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Data.Sqlite;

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

	/// <summary>SQLite where a missing table is transient but may have run, as a lost connection: only reads retry it.</summary>
	private sealed class LostConnectionDialect : SqliteDialect
	{
		public override bool IsTransient(DbException exception) => exception.Message.Contains("no such table", StringComparison.Ordinal);
	}

	private sealed class TransientFailure() : DbException("transient");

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

	[Fact]
	public async Task Command_InsideAnAmbientTransaction_IsNotRetried()
	{
		using var database = new SharedSqliteDatabase();
		var recovering = new Recovering(database.ConnectionString, recover: false);
		await using DataConnectionScope scope = Scope(database);
		using var flakes = new DataRepository<Flake>(scope, Accessor, recovering);
		await scope.EnsureOpenAsync();

		using var ambient = new Transactions.TransactionScope(Transactions.TransactionScopeAsyncFlowOption.Enabled);
		await Assert.ThrowsAsync<SqliteException>(() => flakes.InsertAsync(new Flake { Id = 1, Name = "a" }));

		Assert.Equal(1, recovering.Failures);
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
}

[Table("Flakes")]
[DataRecord]
public sealed class Flake
{
	[Key]
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
