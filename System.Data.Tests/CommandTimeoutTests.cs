using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E6: one command timeout for every command and batch of a database, provider-built scopes included.</summary>
public sealed class CommandTimeoutTests
{
	[Fact]
	public void Command_TakesTheTimeout_RoundedUp_BeforeTheHook()
	{
		int seenByHook = -1;
		using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite,
			new DataConnectionScopeOptions { CommandTimeout = TimeSpan.FromSeconds(7.2), ConfigureCommand = command => seenByHook = command.CommandTimeout });

		using DbCommand command = scope.CreateCommand();

		Assert.Equal(8, command.CommandTimeout);
		Assert.Equal(8, seenByHook);
	}

	[Fact]
	public void NegativeTimeout_IsRefused()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => new DataConnectionScopeOptions { CommandTimeout = TimeSpan.FromSeconds(-1) });
		Assert.Throws<ArgumentOutOfRangeException>(() =>
			new ServiceCollection().AddXData(data => data.UseSqlite("Data Source=:memory:").CommandTimeout(TimeSpan.FromSeconds(-1))));
	}

	[Fact]
	public async Task Batch_TakesTheTimeout()
	{
		var connection = new BatchingConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer, new DataConnectionScopeOptions { CommandTimeout = TimeSpan.FromSeconds(9) });
		using var beacons = new DataRepository<Beacon>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			beacons.QueryAsync(CancellationToken.None, DataQuery.For<Beacon>().Build(), DataQuery.For<Beacon>().OrderBy(beacon => beacon.Id).Build()));

		Assert.Equal(9, connection.Batch!.Timeout);
	}

	[Fact]
	public void DataBuilder_Timeout_ReachesTheScope()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).CommandTimeout(TimeSpan.FromSeconds(5)));
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope serviceScope = provider.CreateScope();

		using DbCommand command = serviceScope.ServiceProvider.GetRequiredService<IDataConnectionScope>().CreateCommand();

		Assert.Equal(5, command.CommandTimeout);
	}

	[Fact]
	public void ProviderBuiltScope_OfTheNamedConnection_TakesTheTimeout()
	{
		using var database = new SharedSqliteDatabase();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = $"{database.ConnectionString};Provider=Microsoft.Data.Sqlite" })
			.Build();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddXDataConnectionScopeFactoryProvider();
		services.AddXData(data => data.UseConnectionStringName("Db").CommandTimeout(TimeSpan.FromSeconds(5)));
		using ServiceProvider provider = services.BuildServiceProvider();

		using IDataConnectionScope scope = provider.GetRequiredService<IDataConnectionScopeFactoryProvider>().CreateScope("Db");
		using DbCommand command = scope.CreateCommand();

		Assert.Equal(5, command.CommandTimeout);
	}

	[Fact]
	public void ZeroTimeout_WaitsWithoutLimit() => Assert.Equal(0, TimeoutOf(TimeSpan.Zero));

	[Fact]
	public void HugeTimeout_Saturates() => Assert.Equal(int.MaxValue, TimeoutOf(TimeSpan.MaxValue));

	private static int TimeoutOf(TimeSpan timeout)
	{
		using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite,
			new DataConnectionScopeOptions { CommandTimeout = timeout });
		using DbCommand command = scope.CreateCommand();
		return command.CommandTimeout;
	}

	[Fact] // one post-configuration of the provider's scope options, however many registrations
	public void ScopeFactoryProvider_RegisteredTwice_PostConfiguresOnce()
	{
		var services = new ServiceCollection();
		services.AddXDataConnectionScopeFactoryProvider();
		services.AddXDataConnectionScopeFactoryProvider();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPostConfigureOptions<DataConnectionScopeOptions>));
	}

	[Fact]
	public void KeyedDatabase_TakesItsOwnTimeout()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData("other", data => data.UseSqlite(database.ConnectionString).CommandTimeout(TimeSpan.FromSeconds(6)));
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope serviceScope = provider.CreateScope();

		using DbCommand command = serviceScope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("other").CreateCommand();

		Assert.Equal(6, command.CommandTimeout);
	}

	[Fact]
	public void ProviderInvariantNameOverload_TakesTheTimeout()
	{
		using var database = new SharedSqliteDatabase();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Db"] = database.ConnectionString })
			.Build();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddXDataConnectionScopeFactoryProvider();
		services.AddXData(data => data.UseConnectionStringName("Db").CommandTimeout(TimeSpan.FromSeconds(4)));
		using ServiceProvider provider = services.BuildServiceProvider();

		using IDataConnectionScope scope = provider.GetRequiredService<IDataConnectionScopeFactoryProvider>()
			.GetScopeFactory("Db", "Microsoft.Data.Sqlite").CreateScope();
		using DbCommand command = scope.CreateCommand();

		Assert.Equal(4, command.CommandTimeout);
	}

	[Fact]
	public async Task RepositoryCommand_TakesTheTimeout_BeforeTheHook()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE TimedRows (Id INTEGER PRIMARY KEY)");
		var seen = new List<int>();
		using var scope = new DataConnectionScope(db.Connection, SqlDialect.SQLite,
			new DataConnectionScopeOptions { CommandTimeout = TimeSpan.FromSeconds(3), ConfigureCommand = command => seen.Add(command.CommandTimeout) });
		using var rows = new DataRepository<TimedRow>(scope, db.Accessor);

		_ = await rows.QueryAsync(DataQuery.For<TimedRow>().Build()).ToListAsync();

		Assert.NotEmpty(seen);
		Assert.All(seen, seconds => Assert.Equal(3, seconds));
	}

	/// <summary>A connection whose batches record their timeout and fail when executed.</summary>
	private sealed class BatchingConnection : DbConnection
	{
		private ConnectionState _state;

		public RecordingBatch? Batch { get; private set; }

		[AllowNull]
		public override string ConnectionString { get; set; } = "";

		public override string Database => "batching";

		public override string DataSource => "batching";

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

		protected override DbBatch CreateDbBatch() => Batch = new RecordingBatch();
	}

	private sealed class RecordingBatch : DbBatch
	{
		private readonly Commands _commands = new();

		public override int Timeout { get; set; }

		protected override DbBatchCommandCollection DbBatchCommands => _commands;

		protected override DbConnection? DbConnection { get; set; }

		protected override DbTransaction? DbTransaction { get; set; }

		protected override DbBatchCommand CreateDbBatchCommand() => new Command();

		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new InvalidOperationException("recorded");

		protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
			Task.FromException<DbDataReader>(new InvalidOperationException("recorded"));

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
			[AllowNull]
			public override string CommandText { get; set; } = "";

			public override CommandType CommandType { get; set; }

			public override int RecordsAffected => 0;

			protected override DbParameterCollection DbParameterCollection => throw new NotSupportedException();
		}

		private sealed class Commands : DbBatchCommandCollection
		{
			private readonly List<DbBatchCommand> _items = [];

			public override int Count => _items.Count;

			public override bool IsReadOnly => false;

			public override void Add(DbBatchCommand item) => _items.Add(item);

			public override void Clear() => _items.Clear();

			public override bool Contains(DbBatchCommand item) => _items.Contains(item);

			public override void CopyTo(DbBatchCommand[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

			public override IEnumerator<DbBatchCommand> GetEnumerator() => _items.GetEnumerator();

			public override int IndexOf(DbBatchCommand item) => _items.IndexOf(item);

			public override void Insert(int index, DbBatchCommand item) => _items.Insert(index, item);

			public override bool Remove(DbBatchCommand item) => _items.Remove(item);

			public override void RemoveAt(int index) => _items.RemoveAt(index);

			protected override DbBatchCommand GetBatchCommand(int index) => _items[index];

			protected override void SetBatchCommand(int index, DbBatchCommand batchCommand) => _items[index] = batchCommand;
		}
	}
}

[Table("TimedRows")]
[DataRecord]
public sealed class TimedRow
{
	public int Id { get; set; }
}
