using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace System.Data.Tests;

/// <summary>
/// A scope created over a <see cref="DbDataSource"/> leases a connection per command and pins one only while a
/// transaction, an explicit <see cref="IDataConnectionScope.Connection"/> access or a private in-memory database
/// needs it.
/// </summary>
public sealed class DataConnectionLeaseTests : IAsyncLifetime
{
	private readonly string _path = Path.Combine(Path.GetTempPath(), $"xp-lease-{Guid.NewGuid():N}.db");
	private CountingDataSource _source = null!;

	private static DataSqlServiceAccessor Accessor => new(new LiteDataSqlBuilder(), new DataSqlMapper());

	public async Task InitializeAsync()
	{
		_source = new CountingDataSource($"Data Source={_path};Pooling=False;Default Timeout=30");
		await CreateTableAsync(_source);
	}

	public async Task DisposeAsync()
	{
		await _source.DisposeAsync();
		SqliteConnection.ClearAllPools();
		foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
		{
			try { File.Delete(file); } catch (IOException) { }
		}
	}

	// ---------------------------------------------------------------- lease per command

	[Fact]
	public async Task Commands_OutsideATransaction_ReturnTheirConnectionAtOnce()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });
		Assert.Equal(0, _source.OpenNow);

		long count = await repository.CountAsync(AllItems());
		Assert.Equal(1, count);
		Assert.Equal(0, _source.OpenNow);
		Assert.Equal(2, _source.Opened);
	}

	[Fact]
	public async Task AnOpenReader_KeepsItsLease_UntilItIsDisposed_WhileOtherCommandsLeaseTheirOwn()
	{
		await SeedAsync(3);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		await using (IAsyncEnumerator<LeaseItem> reader = repository.QueryAsync(AllItems()).GetAsyncEnumerator())
		{
			Assert.True(await reader.MoveNextAsync());
			Assert.Equal(1, _source.OpenNow);

			// A second command while the reader streams: its own connection, not the reader's.
			Assert.Equal(3, await repository.CountAsync(AllItems()));
			Assert.Equal(2, _source.MaxOpen);
			Assert.Equal(1, _source.OpenNow);
		}

		Assert.Equal(0, _source.OpenNow);
	}

	[Fact]
	public async Task WhenAll_OutsideATransaction_IsLegal()
	{
		await SeedAsync(4);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		long[] counts = await Task.WhenAll(Enumerable.Range(0, 16)
			.Select(_ => Task.Run(() => repository.CountAsync(AllItems()))));

		Assert.All(counts, count => Assert.Equal(4, count));
		Assert.Equal(0, _source.OpenNow);
	}

	[Fact]
	public async Task ATransaction_PinsOneConnection_AndReleasesItWhenItCompletes()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		await using (IDataTransaction transaction = await scope.BeginTransactionAsync())
		{
			await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });
			await repository.InsertAsync(new LeaseItem { Name = "b", Quantity = 2 });
			Assert.Equal(2, await repository.CountAsync(AllItems()));
			Assert.Equal(1, _source.Opened);
			Assert.Equal(1, _source.OpenNow);

			await transaction.CommitAsync();
			Assert.Equal(0, _source.OpenNow);
		}

		Assert.Equal(2, await repository.CountAsync(AllItems()));
		Assert.Equal(0, _source.OpenNow);
	}

	[Fact]
	public async Task ARolledBackTransaction_LeavesNothingBehind()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		await using (IDataTransaction transaction = await scope.BeginTransactionAsync())
		{
			await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });
			await transaction.RollbackAsync();
		}

		Assert.Equal(0, await repository.CountAsync(AllItems()));
		Assert.Equal(0, _source.OpenNow);
	}

	[Fact]
	public async Task OverlappingCommands_InsideATransaction_FailLoudly()
	{
		await SeedAsync(2);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		await using IAsyncEnumerator<LeaseItem> reader = repository.QueryAsync(AllItems()).GetAsyncEnumerator();
		Assert.True(await reader.MoveNextAsync());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => repository.CountAsync(AllItems()));
		Assert.Contains("transaction", exception.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task SequentialCommands_InsideATransaction_ShareItsConnection()
	{
		await SeedAsync(2);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		List<LeaseItem> items = [];
		await foreach (LeaseItem item in repository.QueryAsync(AllItems()))
		{
			items.Add(item);
		}

		Assert.Equal(2, items.Count);
		Assert.Equal(2, await repository.CountAsync(AllItems()));
		Assert.Equal(1, _source.Opened);
	}

	[Fact]
	public async Task LeasesInsideATransaction_CarryIt()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();

		await using DataConnectionLease lease = await scope.LeaseAsync();

		Assert.Same(transaction.DbTransaction, lease.Transaction);
		await using DbCommand command = lease.CreateCommand();
		Assert.Same(transaction.DbTransaction, command.Transaction);
	}

	[Fact]
	public async Task ALease_ReturnsItsConnection_Once()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);

		DataConnectionLease lease = await scope.LeaseAsync();
		Assert.Equal(ConnectionState.Open, lease.Connection.State);
		Assert.Equal(1, _source.OpenNow);

		await lease.DisposeAsync();
		lease.Dispose();

		Assert.Equal(0, _source.OpenNow);
		Assert.Equal(1, _source.Disposed);
		Assert.Throws<ObjectDisposedException>(() => lease.Connection);
	}

	[Fact]
	public async Task TouchingConnection_PinsTheScope()
	{
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);

		DbConnection pinned = scope.Connection;

		await using (DataConnectionLease first = await scope.LeaseAsync())
		{
			Assert.Same(pinned, first.Connection);
		}

		await using (DataConnectionLease second = await scope.LeaseAsync())
		{
			Assert.Same(pinned, second.Connection);
		}

		Assert.Equal(1, _source.Opened);
		Assert.Equal(ConnectionState.Open, pinned.State);
	}

	[Fact]
	public async Task SessionState_IsLostBetweenLeases_AndKeptWhenPinned()
	{
		await using (DataConnectionScope leasing = new(_source, SqlDialect.SQLite))
		await using (DataRepository<LeaseItem> repository = new(leasing, Accessor))
		{
			await repository.ExecuteAsync("CREATE TEMP TABLE Session (Value INTEGER)");
			await Assert.ThrowsAsync<SqliteException>(() => repository.ExecuteAsync("INSERT INTO Session VALUES (1)"));
		}

		await using DataConnectionScope pinned = new(_source, SqlDialect.SQLite, pinConnection: true);
		await using DataRepository<LeaseItem> pinnedRepository = new(pinned, Accessor);

		await pinnedRepository.ExecuteAsync("CREATE TEMP TABLE Session (Value INTEGER)");
		Assert.Equal(1, await pinnedRepository.ExecuteAsync("INSERT INTO Session VALUES (1)"));
		Assert.Equal(1, _source.OpenNow);
	}

	[Theory]
	[InlineData("Data Source=:memory:")]
	[InlineData("Data Source=items;Mode=Memory")]
	[InlineData("Filename=:memory:;Foreign Keys=True")]
	public async Task APrivateInMemoryDatabase_IsPinned(string connectionString)
	{
		await using CountingDataSource source = new(connectionString);
		await using DataConnectionScope scope = new(source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		// Each connection to a private in-memory database is a new, empty database: leasing would lose the table.
		await repository.ExecuteAsync(CreateTableSql);
		await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });

		Assert.Equal(1, await repository.CountAsync(AllItems()));
		Assert.Equal(1, source.Opened);
	}

	[Fact]
	public async Task ASharedInMemoryDatabase_IsLeased()
	{
		string connectionString = $"Data Source=xp-shared-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
		await using SqliteConnection keeper = new(connectionString);
		await keeper.OpenAsync();
		await using CountingDataSource source = new(connectionString);
		await using DataConnectionScope scope = new(source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		await repository.ExecuteAsync(CreateTableSql);
		await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });

		Assert.Equal(1, await repository.CountAsync(AllItems()));
		Assert.Equal(3, source.Opened);
		Assert.Equal(0, source.OpenNow);
	}

	[Fact]
	public async Task AScopeOverAConnection_StaysPinned()
	{
		await using SqliteConnection connection = new($"Data Source={_path};Pooling=False");
		await using DataConnectionScope scope = new(connection, SqlDialect.SQLite);

		await using (DataConnectionLease lease = await scope.LeaseAsync())
		{
			Assert.Same(connection, lease.Connection);
		}

		Assert.Equal(ConnectionState.Open, connection.State);
	}

	[Fact]
	public async Task DisposingTheScope_ReleasesThePinnedConnection()
	{
		DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		IDataTransaction transaction = await scope.BeginTransactionAsync();
		Assert.Equal(1, _source.OpenNow);

		await scope.DisposeAsync();

		Assert.True(transaction.IsCompleted || _source.OpenNow == 0);
		Assert.Equal(0, _source.OpenNow);
		await Assert.ThrowsAsync<ObjectDisposedException>(async () => await scope.LeaseAsync());
	}

	[Fact]
	public async Task AScopeWithoutLeaseSupport_LendsItsOwnConnection()
	{
		await using SqliteConnection connection = new($"Data Source={_path};Pooling=False");
		await using BorrowingScope scope = new(connection);
		IDataConnectionScope contract = scope;

		await using (DataConnectionLease lease = await contract.LeaseAsync())
		{
			Assert.Same(connection, lease.Connection);
			Assert.Equal(ConnectionState.Open, connection.State);
		}

		using (DataConnectionLease lease = contract.Lease())
		{
			Assert.Same(connection, lease.Connection);
		}

		// Borrowed, not owned: the scope's connection survives its leases.
		Assert.Equal(ConnectionState.Open, connection.State);
	}

	[Fact]
	public void TheSynchronousLease_FollowsTheSameRules()
	{
		using DataConnectionScope scope = new(_source, SqlDialect.SQLite);

		using (DataConnectionLease lease = scope.Lease())
		{
			Assert.Equal(ConnectionState.Open, lease.Connection.State);
			Assert.Null(lease.Transaction);
		}

		Assert.Equal(0, _source.OpenNow);

		using IDataTransaction transaction = scope.BeginTransaction();
		using (DataConnectionLease inTransaction = scope.Lease())
		{
			Assert.Same(transaction.DbTransaction, inTransaction.Transaction);
			Assert.Throws<InvalidOperationException>(() => scope.Lease());
		}

		transaction.Commit();
		Assert.Equal(0, _source.OpenNow);
	}

	// ---------------------------------------------------------------- paged count

	[Fact]
	public async Task PagedTotal_IsKnownWhileTheReaderStreams()
	{
		await SeedAsync(5);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		IAsyncPagedEnumerable<string> paged = repository.QueryPagedAsync(
			DataQuery.For<LeaseItem>().OrderBy(i => i.Id).Take(2).Select(i => i.Name));

		await using IAsyncEnumerator<string> reader = paged.GetAsyncEnumerator();
		Assert.True(await reader.MoveNextAsync());

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(5, pagination.TotalCount);
		Assert.Equal(2, pagination.PageSize);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task PagedTotal_InsideATransaction_ComesWithTheRows(bool askFirst)
	{
		await SeedAsync(5);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);
		await using IDataTransaction transaction = await scope.BeginTransactionAsync();
		await repository.InsertAsync(new LeaseItem { Name = "in-transaction", Quantity = 1 });

		IAsyncPagedEnumerable<string> paged = repository.QueryPagedAsync(
			DataQuery.For<LeaseItem>().OrderBy(i => i.Id).Take(2).Select(i => i.Name));

		if (askFirst)
		{
			Assert.Equal(6, (await paged.GetPaginationAsync()).TotalCount);
		}

		List<string> names = [];
		await using (IAsyncEnumerator<string> reader = paged.GetAsyncEnumerator())
		{
			while (await reader.MoveNextAsync())
			{
				names.Add(reader.Current);

				// Mid-stream, inside the transaction: answered without a second command on its connection.
				Assert.Equal(6, (await paged.GetPaginationAsync()).TotalCount);
			}
		}

		Assert.Equal(["item-0", "item-1"], names);
		Assert.Equal(1, _source.Opened);
	}

	[Fact]
	public async Task PagedQuery_WithoutPaging_ReportsOnePageOfEverything()
	{
		await SeedAsync(3);
		await using DataConnectionScope scope = new(_source, SqlDialect.SQLite);
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);

		IAsyncPagedEnumerable<string> paged = repository.QueryPagedAsync(
			DataQuery.For<LeaseItem>().OrderBy(i => i.Id).Select(i => i.Name));

		Pagination pagination = await paged.GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
		Assert.Equal(3, pagination.PageSize);
		Assert.Equal(1, pagination.CurrentPage);
	}

	// ---------------------------------------------------------------- data source of a factory

	[Fact]
	public async Task TheProviderFactory_SuppliesTheDataSource()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		await using DataConnectionFactory factory = new(DbProviders.SQLite.InvariantName, $"Data Source={_path};Pooling=False");

		DbDataSource dataSource = factory.DataSource;

		Assert.Same(dataSource, factory.DataSource);
		Assert.Equal(factory.ConnectionString, dataSource.ConnectionString);
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		Assert.IsType<SqliteConnection>(connection);
	}

	[Fact]
	public async Task AFactoryWithoutADataSource_GetsOneOverItsConnections()
	{
		ConnectionOnlyFactory factory = new($"Data Source={_path};Pooling=False");
		IDataConnectionFactory contract = factory;

		DbDataSource dataSource = contract.DataSource;

		Assert.Same(dataSource, contract.DataSource);
		Assert.Equal(factory.ConnectionString, dataSource.ConnectionString);
		await using DbConnection connection = await dataSource.OpenConnectionAsync();
		Assert.Equal(ConnectionState.Open, connection.State);
		Assert.Equal(1, factory.Created);
	}

	[Fact]
	public async Task TheScopeFactory_LeasesFromTheFactorysDataSource()
	{
		ConnectionOnlyFactory factory = new($"Data Source={_path};Pooling=False");
		DataConnectionScopeFactory scopeFactory = new(factory);

		await using IDataConnectionScope scope = scopeFactory.CreateScope();
		await using DataRepository<LeaseItem> repository = new(scope, Accessor);
		await repository.InsertAsync(new LeaseItem { Name = "a", Quantity = 1 });
		Assert.Equal(1, await repository.CountAsync(AllItems()));

		Assert.Equal(2, factory.Created);

		await using IDataConnectionScope pinned = new DataConnectionScopeFactory(factory, pinConnection: true).CreateScope();
		await using DataRepository<LeaseItem> pinnedRepository = new(pinned, Accessor);
		Assert.Equal(1, await pinnedRepository.CountAsync(AllItems()));
		Assert.Equal(1, await pinnedRepository.CountAsync(AllItems()));
		Assert.Equal(3, factory.Created);
	}

	[Fact]
	public void AConfigurationReload_KeepsTheFactoryOfAnUnchangedConnectionString()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		IConfigurationRoot configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["ConnectionStrings:Main"] = $"Data Source={_path};Provider={DbProviders.SQLite.InvariantName}"
			})
			.Build();
		using DataConnectionFactoryProvider provider = new(configuration);
		IDataConnectionFactory before = provider.GetFactory("Main");
		DbDataSource dataSource = before.DataSource;

		configuration.Reload();

		// Its data source owns the pool the scopes created before the reload lease from.
		Assert.Same(before, provider.GetFactory("Main"));
		Assert.Same(dataSource, provider.GetFactory("Main").DataSource);
	}

	[Fact]
	public void DisposingTheProvider_DisposesTheDataSourcesOfItsFactories()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		IConfigurationRoot configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["ConnectionStrings:Main"] = $"Data Source={_path};Provider={DbProviders.SQLite.InvariantName}"
			})
			.Build();
		DataConnectionFactoryProvider provider = new(configuration);
		IDataConnectionFactory factory = provider.GetFactory("Main");
		_ = factory.DataSource;

		provider.Dispose();

		Assert.Throws<ObjectDisposedException>(() => factory.DataSource);
	}

	// ---------------------------------------------------------------- helpers

	private const string CreateTableSql =
		"CREATE TABLE LeaseItems (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Quantity INTEGER NOT NULL)";

	internal static DataQuery<LeaseItem, LeaseItem> AllItems() => DataQuery.For<LeaseItem>().OrderBy(i => i.Id).Select(i => i);

	internal static async Task CreateTableAsync(CountingDataSource source)
	{
		await using (DbConnection connection = await source.OpenConnectionAsync())
		await using (DbCommand command = connection.CreateCommand())
		{
			command.CommandText = "PRAGMA journal_mode = WAL; " + CreateTableSql;
			_ = await command.ExecuteNonQueryAsync();
		}

		source.Reset();
	}

	private async Task SeedAsync(int count)
	{
		await using (DbConnection connection = await _source.OpenConnectionAsync())
		{
			for (int i = 0; i < count; i++)
			{
				await using DbCommand command = connection.CreateCommand();
				command.CommandText = $"INSERT INTO LeaseItems (Name, Quantity) VALUES ('item-{i}', {i + 1})";
				_ = await command.ExecuteNonQueryAsync();
			}
		}

		_source.Reset();
	}

	[Table("LeaseItems")]
	public sealed class LeaseItem
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public int Quantity { get; set; }
	}

	/// <summary>A SQLite data source that counts the connections it hands out and how many are open.</summary>
	internal sealed class CountingDataSource(string connectionString) : DbDataSource
	{
		private int _opened;
		private int _openNow;
		private int _maxOpen;
		private int _disposed;

		public override string ConnectionString { get; } = connectionString;

		public int Opened => Volatile.Read(ref _opened);

		public int OpenNow => Volatile.Read(ref _openNow);

		public int MaxOpen => Volatile.Read(ref _maxOpen);

		public int Disposed => Volatile.Read(ref _disposed);

		public void Reset()
		{
			_opened = 0;
			_maxOpen = 0;
			_disposed = 0;
		}

		protected override DbConnection CreateDbConnection() => new CountingConnection(this, ConnectionString);

		private void OnOpened()
		{
			Interlocked.Increment(ref _opened);
			int now = Interlocked.Increment(ref _openNow);
			int max;
			while (now > (max = Volatile.Read(ref _maxOpen)) && Interlocked.CompareExchange(ref _maxOpen, now, max) != max)
			{
			}
		}

		private void OnClosed() => Interlocked.Decrement(ref _openNow);

		private void OnDisposed() => Interlocked.Increment(ref _disposed);

		private sealed class CountingConnection(CountingDataSource owner, string connectionString) : DbConnection
		{
			private readonly SqliteConnection _inner = new(connectionString);
			private bool _counted;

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

			public override void Open()
			{
				_inner.Open();
				Count();
			}

			public override async Task OpenAsync(CancellationToken cancellationToken)
			{
				await _inner.OpenAsync(cancellationToken);
				Count();
			}

			public override void Close()
			{
				Uncount();
				_inner.Close();
			}

			protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
				_inner.BeginTransaction(isolationLevel);

			protected override DbCommand CreateDbCommand() => _inner.CreateCommand();

			protected override void Dispose(bool disposing)
			{
				if (disposing)
				{
					Uncount();
					_inner.Dispose();
					owner.OnDisposed();
				}

				base.Dispose(disposing);
			}

			private void Count()
			{
				_counted = true;
				owner.OnOpened();
			}

			private void Uncount()
			{
				if (_counted)
				{
					_counted = false;
					owner.OnClosed();
				}
			}
		}
	}

	/// <summary>A custom scope written before leases existed: it only knows its one connection.</summary>
	private sealed class BorrowingScope(DbConnection connection) : IDataConnectionScope
	{
		public DbConnection Connection { get; } = connection;
		public SqlDialect Dialect => SqlDialect.SQLite;
		public IDataTransaction? CurrentTransaction => null;
		public bool HasActiveTransaction => false;

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted) =>
			throw new NotSupportedException();

		public DbCommand CreateCommand() => Connection.CreateCommand();

		public DbCommand CreateCommand(SqlQueryResult queryResult) => throw new NotSupportedException();

		public void Dispose() => Connection.Dispose();

		public ValueTask DisposeAsync() => Connection.DisposeAsync();
	}

	/// <summary>A custom factory written before data sources existed: it only creates connections.</summary>
	private sealed class ConnectionOnlyFactory(string connectionString) : IDataConnectionFactory
	{
		private int _created;

		public int Created => Volatile.Read(ref _created);
		public string ProviderInvariantName => DbProviders.SQLite.InvariantName;
		public string ConnectionString { get; } = connectionString;
		public SqlDialect Dialect => SqlDialect.SQLite;

		public DbConnection CreateConnection()
		{
			Interlocked.Increment(ref _created);
			return new SqliteConnection(ConnectionString);
		}

		public async Task<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default)
		{
			DbConnection connection = CreateConnection();
			await connection.OpenAsync(cancellationToken);
			return connection;
		}

		public DbConnection CreateOpenConnection()
		{
			DbConnection connection = CreateConnection();
			connection.Open();
			return connection;
		}
	}
}
