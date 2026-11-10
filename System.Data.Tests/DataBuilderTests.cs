using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>S4: <c>AddXData</c> registers a database — or several, keyed — end to end.</summary>
public sealed class DataBuilderTests
{
	private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

	[Fact]
	public async Task Builder_RegistersAResolvableDatabase()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>());
		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(1, database.Count());
	}

	private sealed class NarrowSqlite : SqliteDialect
	{
		public override int MaxInClauseValues => 2;
	}

	[Fact]
	public async Task UseSqlDialect_WritesWithTheCustomDefinitionAndTheOptions()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseSqlite(database.ConnectionString)
			.UseSqlDialect(new NarrowSqlite())
			.ConfigureSqlBuilder(options => options.NullSemantics = NullSemantics.CSharp)
			.AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		var builder = Assert.IsType<DataSqlBuilder>(scope.ServiceProvider.GetRequiredService<IDataSqlServiceAccessor>().DataSqlBuilder);
		List<int> ids = [1, 2, 3];
		string sql = builder.BuildSelect(DataQuery.For<Note>().Where(n => ids.Contains(n.Id)).Build()).Sql;

		Assert.IsType<NarrowSqlite>(builder.Definition);
		Assert.Equal(NullSemantics.CSharp, builder.Options.NullSemantics);
		Assert.Contains(" OR ", sql, StringComparison.Ordinal);
		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });
		Assert.Equal(1, database.Count());
	}

	[Fact]
	public async Task UseSqlDialect_OfAnotherDialect_Throws()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).UseSqlDialect(new SqlServerDialect()));
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
			() => provider.GetRequiredService<IDataSqlServiceAccessor>());

		Assert.Contains("SqlServer", exception.Message, StringComparison.Ordinal);
		Assert.Contains("SQLite", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Builder_MixedResolution_UsesOneConnection()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IDataUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IDataUnitOfWork>();
		await using (IDataTransaction transaction = await unitOfWork.BeginTransactionAsync())
		{
			await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });
			await unitOfWork.GetRepository<Note>().InsertAsync(new Note { Id = 2, Text = "b" });
			await transaction.RollbackAsync();
		}

		Assert.Same(scope.ServiceProvider.GetRequiredService<IDataConnectionScope>(), unitOfWork.ConnectionScope);
		Assert.Equal(0, database.Count());
	}

	[Fact]
	public async Task KeyedDatabases_AreIsolated()
	{
		using var a = new SharedSqliteDatabase();
		using var b = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData("a", data => data.UseSqlite(a.ConnectionString).AddRepository<Note>());
		services.AddXData("b", data => data.UseDataSource(SqliteFactory.Instance.CreateDataSource(b.ConnectionString), SqlDialect.SQLite).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("a").InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal((1L, 0L), (a.Count(), b.Count()));
		Assert.NotSame(
			scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("a"),
			scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("b"));
		Assert.Same(
			scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("b"),
			scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>("b").ConnectionScope);
		Assert.IsType<LiteDataSqlBuilder>(scope.ServiceProvider.GetRequiredKeyedService<IDataSqlServiceAccessor>("b").DataSqlBuilder);
		Assert.Null(scope.ServiceProvider.GetService<IDataConnectionScope>());
	}

	[Fact]
	public async Task KeyedInterceptors_StayWithTheirDatabase()
	{
		using var a = new SharedSqliteDatabase();
		using var b = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddSingleton<DataCommandInterceptorChainTests.CallLog>();
		services.AddXData("a", data => data.UseSqlite(a.ConnectionString).AddRepository<Note>().AddInterceptor<DataCommandInterceptorChainTests.FirstInterceptor>());
		services.AddXData("b", data => data.UseSqlite(b.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		DataCommandInterceptorChainTests.CallLog log = provider.GetRequiredService<DataCommandInterceptorChainTests.CallLog>();

		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("b").InsertAsync(new Note { Id = 1, Text = "b" });
		Assert.Empty(log.Calls);
		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("a").InsertAsync(new Note { Id = 1, Text = "a" });
		Assert.Equal(["first"], log.Calls);
	}

	[Fact]
	public async Task ConfigureCommands_ConfiguresTheScopesCommands_BothActionsInOrder()
	{
		using var database = new SharedSqliteDatabase();
		List<string> calls = [];
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseSqlite(database.ConnectionString)
			.ConfigureCommands(command => calls.Add("first " + command.Connection?.GetType().Name))
			.ConfigureCommands(_ => calls.Add("second"))
			.AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(["first SqliteConnection", "second"], calls);
		Assert.Equal(1, database.Count());
	}

	[Fact]
	public async Task ConfigureCommands_OfAKeyedDatabase_StaysWithIt()
	{
		using var a = new SharedSqliteDatabase();
		using var b = new SharedSqliteDatabase();
		List<string> calls = [];
		var services = new ServiceCollection();
		services.AddXData("a", data => data.UseSqlite(a.ConnectionString).ConfigureCommands(_ => calls.Add("a")).AddRepository<Note>());
		services.AddXData("b", data => data.UseSqlite(b.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider(Strict);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("b").InsertAsync(new Note { Id = 1, Text = "b" });
		using (scope.ServiceProvider.GetRequiredKeyedService<IDataConnectionScope>("b").CreateCommand())
		{
			Assert.Empty(calls);
		}

		await scope.ServiceProvider.GetRequiredKeyedService<IDataRepository<Note>>("a").InsertAsync(new Note { Id = 1, Text = "a" });
		Assert.Equal(["a"], calls);
	}

	[Fact]
	public void ConfigureCommands_Null_Throws() =>
		Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddXData(data => data.UseSqlite("Data Source=:memory:").ConfigureCommands(null!)));

	[Fact]
	public void Builder_WithoutUse_Throws() =>
		Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddXData(data => data.AddRepository<Note>()));

	[Fact]
	public void Builder_WithTwoUses_Throws()
	{
		using var database = new SharedSqliteDatabase();

		Assert.Throws<InvalidOperationException>(() =>
			new ServiceCollection().AddXData(data => data.UseSqlite(database.ConnectionString).UseSqlite(database.ConnectionString)));
	}

	[Fact]
	public async Task FlatRegistrations_StillResolve()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXDataConnectionSQLite(database.ConnectionString);
		services.AddXDataConnectionScopeFactory();
		services.AddXDataConnectionScope();
		services.AddXDataSqlServiceAccessorFor(SqlDialect.SQLite);
		services.AddXDataUnitOfWork();
		services.AddXDataRepository<Note>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(1, database.Count());
	}
}
