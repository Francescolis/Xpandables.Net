using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>
/// Defects of System.Data fixed in 10.1.0.
/// </summary>
public sealed class DataCorrectnessTests
{
	// ---------------------------------------------------------------- registrations

	[Fact]
	public void KeyedRepositoryRegistration_UsesTheKey()
	{
		ServiceCollection services = new();

		services.AddXDataRepositoryKeyed<IItemRepository, ItemRepository>("reporting");

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IItemRepository));
		Assert.True(descriptor.IsKeyedService);
		Assert.Equal("reporting", descriptor.ServiceKey);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task FactoryRepositoryRegistration_ReleasesTheScopeItCreated(bool keyed)
	{
		List<DataConnectionScope> created = [];
		ServiceCollection services = new();
		services.AddSingleton<IDataSqlServiceAccessor>(new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));

		Func<IServiceProvider, IDataConnectionScope> factory = _ =>
		{
			DataConnectionScope scope = new(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);
			created.Add(scope);
			return scope;
		};

		if (keyed)
		{
			services.AddXDataRepositoryKeyed<IItemRepository, ItemRepository>("k", factory);
		}
		else
		{
			services.AddXDataRepository<IItemRepository, ItemRepository>(factory);
		}

		await using (ServiceProvider provider = services.BuildServiceProvider())
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			_ = keyed
				? scope.ServiceProvider.GetRequiredKeyedService<IItemRepository>("k")
				: scope.ServiceProvider.GetRequiredService<IItemRepository>();
		}

		DataConnectionScope connectionScope = Assert.Single(created);
		Assert.Throws<ObjectDisposedException>(() => connectionScope.Connection);
	}

	[Fact]
	public void DefaultRegistrations_DoNotDuplicate()
	{
		ServiceCollection services = new();

		services.AddXDataMsSqlBuilder().AddXDataMsSqlBuilder();
		services.AddXDataSqlMapper().AddXDataSqlMapper();
		services.AddXDataConnectionScopeFactory().AddXDataConnectionScopeFactory();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SqlServer).AddXDataSqlServiceAccessorFor(SqlDialect.SqlServer);

		Assert.Single(services, d => d.ServiceType == typeof(IDataSqlBuilder));
		Assert.Single(services, d => d.ServiceType == typeof(IDataSqlMapper));
		Assert.Single(services, d => d.ServiceType == typeof(IDataConnectionScopeFactory));
		Assert.Single(services, d => d.ServiceType == typeof(IDataSqlServiceAccessor));
	}

	[Fact]
	public void DialectSpecificRegistrations_TheLastOneWins_ForTheConnectionAsForTheBuilder()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		ServiceCollection services = new();
		services.AddXDataConnectionMsSqlServer("Server=.;Database=a");
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SqlServer);

		// The connection used to keep the first registration and the builder the last: SQL Server connection,
		// SQLite SQL.
		services.AddXDataConnectionSQLite("Data Source=:memory:");
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);

		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.Equal(SqlDialect.SQLite, provider.GetRequiredService<IDataConnectionFactory>().Dialect);
		Assert.Equal(SqlDialect.SQLite, provider.GetRequiredService<IDataSqlBuilder>().Dialect);
	}

	[Fact]
	public void Repository_WithAScopeAndABuilderOfDifferentDialects_IsRejected()
	{
		DataConnectionScope scope = new(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			new ItemRepository(scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper())));

		Assert.Contains("SQLite", exception.Message, StringComparison.Ordinal);
	}

	// ---------------------------------------------------------------- connections

	[Fact]
	public void ConnectionStringWithoutAProvider_IsReportedInsteadOfAssumingSqlServer()
	{
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Main"] = "Host=localhost;Database=a" })
			.Build();
		using DataConnectionFactoryProvider provider = new(configuration);

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => provider.GetFactory("Main"));

		Assert.Contains("Provider", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ChangedConnectionString_IsNotServedFromTheCache()
	{
		DbProviderFactories.RegisterFactory(DbProviders.SQLite.InvariantName, SqliteFactory.Instance);
		IConfigurationRoot configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["ConnectionStrings:Main"] = "Data Source=first.db;Provider=Microsoft.Data.Sqlite"
			})
			.Build();
		using DataConnectionFactoryProvider provider = new(configuration);
		_ = provider.GetFactory("Main");

		configuration["ConnectionStrings:Main"] = "Data Source=second.db;Provider=Microsoft.Data.Sqlite";

		Assert.Contains("second.db", ((DataConnectionFactory)provider.GetFactory("Main")).ConnectionString, StringComparison.Ordinal);
	}

	[Fact]
	public void BeginTransaction_OnAScopeNotYetOpened_OpensTheConnection()
	{
		using DataConnectionScope scope = new(new SqliteConnection("Data Source=:memory:"), SqlDialect.SQLite);

		using IDataTransaction transaction = scope.BeginTransaction();

		Assert.Equal(ConnectionState.Open, scope.Connection.State);
	}

	[Fact]
	public async Task Dispose_WhileTheConnectionIsOpening_ReleasesEveryWaiter()
	{
		StrictConnection connection = new();
		DataConnectionScope scope = new(connection, SqlDialect.SQLite);

		Task first = scope.EnsureOpenAsync().AsTask();
		await connection.OpeningStarted.Task;
		Task second = scope.EnsureOpenAsync().AsTask();

		scope.Dispose();
		connection.ReleaseOpen();

		Task all = Task.WhenAll(first, second).ContinueWith(static _ => { }, TaskScheduler.Default);
		Assert.True(await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10))) == all, "A caller opening the connection never completed.");
		Assert.False(first.Exception?.InnerException is ObjectDisposedException { ObjectName: null } ode
			&& ode.Message.Contains("semaphore", StringComparison.OrdinalIgnoreCase),
			"The caller that was opening the connection failed on the disposal of the scope's lock.");
	}

	// ---------------------------------------------------------------- inserts

	[Fact]
	public async Task InsertWithIdentity_ConvertsTheProviderValue()
	{
		await using SqliteItems items = await SqliteItems.CreateAsync();

		int id = await items.Repository.InsertAsync<int>(new Item { Name = "a", Quantity = 1 });

		Assert.Equal(1, id);
	}

	[Fact]
	public async Task InsertBatch_LargerThanTheParameterLimit_IsSplit()
	{
		await using SqliteItems items = await SqliteItems.CreateAsync();
		Item[] batch = [.. Enumerable.Range(0, 20_000).Select(i => new Item { Name = $"n{i}", Quantity = i })];

		int inserted = await items.Repository.InsertAsync(batch);

		Assert.Equal(20_000, inserted);
		Assert.Equal(20_000L, await items.CountAsync());
	}

	[Fact]
	public void SqlServerInsertBatches_StayUnderTheParameterLimit()
	{
		MsDataSqlBuilder builder = new();
		Item[] batch = [.. Enumerable.Range(0, 3_000).Select(i => new Item { Name = $"n{i}", Quantity = i })];

		IReadOnlyList<SqlQueryResult> statements = ((IDataSqlBuilder)builder).BuildInsertBatches(batch);

		Assert.True(statements.Count > 1);
		Assert.All(statements, s => Assert.True(s.Parameters.Count <= 2100, $"{s.Parameters.Count} parameters"));
		Assert.Equal(3_000 * 2, statements.Sum(s => s.Parameters.Count));
	}

	[Fact]
	public void OracleInsertBatch_UsesInsertAll()
	{
		SqlQueryResult statement = new OracleDataSqlBuilder().BuildInsertBatch(
			[new Item { Name = "a", Quantity = 1 }, new Item { Name = "b", Quantity = 2 }]);

		Assert.StartsWith("INSERT ALL", statement.Sql, StringComparison.Ordinal);
		Assert.EndsWith("SELECT 1 FROM DUAL", statement.Sql.TrimEnd(), StringComparison.Ordinal);
	}

	[Fact]
	public void MySqlInsertWithIdentity_UsesLastInsertId()
	{
		SqlQueryResult statement = new MyDataSqlBuilder().BuildInsertWithIdentity<Item, int>(new Item { Name = "a", Quantity = 1 });

		Assert.DoesNotContain("RETURNING", statement.Sql, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("LAST_INSERT_ID()", statement.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task OracleInsertWithIdentity_ReadsTheOutputParameter()
	{
		OutputConnection connection = new(returnedIdentity: 42m);
		ItemRepository repository = new(
			new DataConnectionScope(connection, SqlDialect.Oracle),
			new DataSqlServiceAccessor(new OracleDataSqlBuilder(), new DataSqlMapper()));

		int id = await repository.InsertAsync<int>(new Item { Name = "a", Quantity = 1 });

		Assert.Equal(42, id);
		DbParameter output = Assert.Single(connection.LastCommand!.Parameters.Cast<DbParameter>(), p => p.Direction == ParameterDirection.Output);
		Assert.Equal(DbType.Int32, output.DbType);
	}

	// ---------------------------------------------------------------- parameters

	[Fact]
	public void NullParameter_GetsTheTypeOfItsColumn()
	{
		SqlQueryResult insert = new MsDataSqlBuilder().BuildInsert(new Document { Id = new CustomerId(Guid.NewGuid()), Content = null });
		TrackingCommand command = new();

		insert.ApplyParameters(command, SqlDialect.SqlServer);

		TrackingParameter content = command.Tracked.Single(p => p.Value is DBNull);
		Assert.Equal(DbType.Binary, content.DbType);
	}

	[Fact]
	public void WrappedIdentifier_GetsTheTypeOfItsValue()
	{
		SqlQueryResult insert = new MsDataSqlBuilder().BuildInsert(new Document { Id = new CustomerId(Guid.NewGuid()), Content = [1] });
		TrackingCommand command = new();

		insert.ApplyParameters(command, SqlDialect.SqlServer);

		TrackingParameter id = command.Tracked.Single(p => p.Value is Guid);
		Assert.Equal(DbType.Guid, id.DbType);
	}

	[Fact]
	public void PostgreSqlDateTime_IsLeftToTheProvider()
	{
		SqlQueryResult query = new(
			"SELECT 1 WHERE @p0 IS NOT NULL",
			[new SqlParameter { Name = "p0", Value = new DateTime(2026, 9, 24, 12, 0, 0, DateTimeKind.Unspecified) }]);
		TrackingCommand command = new();

		query.ApplyParameters(command, SqlDialect.PostgreSql);

		// DbType.DateTime is timestamptz for Npgsql, which rejects a DateTime that is not UTC; the provider
		// picks timestamp or timestamptz from the value's Kind when no type is forced.
		Assert.False(Assert.Single(command.Tracked).DbTypeWasSet);
	}

	[Fact]
	public void UnknownDialect_HasNoTypeMapper()
	{
		SqlQueryResult query = new("SELECT @p0", [new SqlParameter { Name = "p0", Value = 1 }]);

		// It used to fall back to the SQL Server mapping silently.
		Assert.Throws<ArgumentOutOfRangeException>(() => query.ApplyParameters(new TrackingCommand(), (SqlDialect)99));
	}

	[Fact]
	public void WrappedIdentifier_IsReadBack()
	{
		Guid value = Guid.NewGuid();
		using SqliteConnection connection = new("Data Source=:memory:");
		connection.Open();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = $"SELECT '{value}' AS Id, NULL AS Content";
		using SqliteDataReader reader = command.ExecuteReader();
		Assert.True(reader.Read());

		// Written through its conversion to Guid, a wrapped identifier used to be unreadable.
		Document document = new DataSqlMapper().MapToResult<Document>(reader);

		Assert.Equal(value, document.Id.Value);
	}

	// ---------------------------------------------------------------- mapper

	[Fact]
	public void ClientProjection_DoesNotKeepItsSelectorAliveThroughTheReader()
	{
		using SqliteConnection connection = new("Data Source=:memory:");
		connection.Open();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = "SELECT 1 AS Id, 'a' AS Name, 2 AS Quantity, NULL AS Payload";
		using SqliteDataReader reader = command.ExecuteReader();
		Assert.True(reader.Read());
		DataSqlMapper mapper = new();

		WeakReference selector = MapWithAFreshSelector(mapper, reader);

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(selector.IsAlive, "The mapper kept a per-execution selector alive for as long as the reader lives.");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference MapWithAFreshSelector(DataSqlMapper mapper, DbDataReader reader)
	{
		int offset = Random.Shared.Next(1, 10);

		// A method call cannot be translated to SQL, so the selector runs on the client — the path with the
		// compiled-projection cache.
		Expression<Func<Item, int>> selector = item => AddOffset(item.Quantity, offset);
		DataQuery<Item, int> query = DataQuery.For<Item>().Select(selector);
		Assert.Equal(SelectorEvaluation.Client, query.SelectorEvaluation);

		Assert.Equal(2 + offset, mapper.MapToResult(query, reader));
		return new WeakReference(selector);
	}

	private static int AddOffset(int value, int offset) => value + offset;

	// ---------------------------------------------------------------- types

	[Table("Items")]
	public sealed class Item
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int Id { get; set; }

		public string Name { get; set; } = string.Empty;

		public int Quantity { get; set; }
	}

	[Table("Documents")]
	public sealed class Document
	{
		[Key]
		public CustomerId Id { get; set; }

		public byte[]? Content { get; set; }
	}

	public readonly record struct CustomerId(Guid Value)
	{
		public static implicit operator Guid(CustomerId id) => id.Value;

		public static implicit operator CustomerId(Guid value) => new(value);

		public Guid ToGuid() => Value;

		public static CustomerId FromGuid(Guid value) => new(value);
	}

	public interface IItemRepository : IDataRepository<Item>;

	public sealed class ItemRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
		: DataRepository<Item>(scope, accessor), IItemRepository;

	private sealed class SqliteItems : IAsyncDisposable
	{
		private readonly SqliteConnection _connection;

		private SqliteItems(SqliteConnection connection)
		{
			_connection = connection;
			Repository = new ItemRepository(
				new DataConnectionScope(connection, SqlDialect.SQLite),
				new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
		}

		public ItemRepository Repository { get; }

		public static async Task<SqliteItems> CreateAsync()
		{
			SqliteConnection connection = new("Data Source=:memory:");
			await connection.OpenAsync();
			await using SqliteCommand create = connection.CreateCommand();
			create.CommandText = "CREATE TABLE Items (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Quantity INTEGER NOT NULL)";
			await create.ExecuteNonQueryAsync();
			return new SqliteItems(connection);
		}

		public async Task<long> CountAsync()
		{
			await using SqliteCommand count = _connection.CreateCommand();
			count.CommandText = "SELECT COUNT(*) FROM Items";
			return (long)(await count.ExecuteScalarAsync())!;
		}

		public async ValueTask DisposeAsync()
		{
			await Repository.DisposeAsync();
			await _connection.DisposeAsync();
		}
	}

	internal sealed class TrackingParameter : DbParameter
	{
		private DbType _dbType;

		public bool DbTypeWasSet { get; private set; }

		public override DbType DbType
		{
			get => _dbType;
			set
			{
				_dbType = value;
				DbTypeWasSet = true;
			}
		}

		[AllowNull]
		public override string ParameterName { get; set; }
		public override object? Value { get; set; }
		public override ParameterDirection Direction { get; set; }
		public override bool IsNullable { get; set; }
		[AllowNull]
		public override string SourceColumn { get; set; }
		public override bool SourceColumnNullMapping { get; set; }
		public override int Size { get; set; }
		public override DataRowVersion SourceVersion { get; set; }
		public override void ResetDbType() { }
	}

	internal sealed class TrackingCommand : DbCommand
	{
		private readonly List<DbParameter> _parameters = [];

		public IEnumerable<TrackingParameter> Tracked => _parameters.Cast<TrackingParameter>();

		[AllowNull]
		public override string CommandText { get; set; } = string.Empty;
		public override int CommandTimeout { get; set; }
		public override CommandType CommandType { get; set; }
		public override UpdateRowSource UpdatedRowSource { get; set; }
		protected override DbConnection? DbConnection { get; set; }
		protected override DbTransaction? DbTransaction { get; set; }
		public override bool DesignTimeVisible { get; set; }
		protected override DbParameterCollection DbParameterCollection => new FakeDbParameterCollection(_parameters);

		public override void Cancel() { }
		public override int ExecuteNonQuery() => 0;
		public override object? ExecuteScalar() => null;
		public override void Prepare() { }
		protected override DbParameter CreateDbParameter() => new TrackingParameter();
		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
	}

	/// <summary>An open connection whose commands fill their output parameters, as Oracle's RETURNING INTO does.</summary>
	private sealed class OutputConnection(object returnedIdentity) : DbConnection
	{
		public OutputCommand? LastCommand { get; private set; }

		[AllowNull]
		public override string ConnectionString { get; set; } = string.Empty;
		public override string Database => "test";
		public override string DataSource => "test";
		public override string ServerVersion => "1.0";
		public override ConnectionState State => ConnectionState.Open;
		public override void Open() { }
		public override void Close() { }
		public override void ChangeDatabase(string databaseName) { }
		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

		protected override DbCommand CreateDbCommand() => LastCommand = new OutputCommand(returnedIdentity);
	}

	private sealed class OutputCommand(object returnedIdentity) : DbCommand
	{
		private readonly List<DbParameter> _parameters = [];

		[AllowNull]
		public override string CommandText { get; set; } = string.Empty;
		public override int CommandTimeout { get; set; }
		public override CommandType CommandType { get; set; }
		public override UpdateRowSource UpdatedRowSource { get; set; }
		protected override DbConnection? DbConnection { get; set; }
		protected override DbTransaction? DbTransaction { get; set; }
		public override bool DesignTimeVisible { get; set; }
		protected override DbParameterCollection DbParameterCollection => new FakeDbParameterCollection(_parameters);

		public override void Cancel() { }

		public override int ExecuteNonQuery()
		{
			foreach (DbParameter parameter in _parameters.Where(p => p.Direction == ParameterDirection.Output))
			{
				parameter.Value = returnedIdentity;
			}

			return 1;
		}

		public override object? ExecuteScalar()
		{
			_ = ExecuteNonQuery();
			return null;
		}

		public override void Prepare() { }
		protected override DbParameter CreateDbParameter() => new FakeDbParameter();
		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();
	}
}
