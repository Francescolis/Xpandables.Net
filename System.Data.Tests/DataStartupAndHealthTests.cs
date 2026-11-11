using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E11: a misconfigured database fails at startup; the health check pings the database.</summary>
public sealed class DataStartupAndHealthTests
{
	public DataStartupAndHealthTests() => DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);

	[Fact]
	public void UnregisteredProvider_FailsStartup()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlServer("Server=db.example;Database=Shop"));
		using ServiceProvider provider = services.BuildServiceProvider();

		OptionsValidationException exception = Assert.Throws<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
		Assert.Contains("Microsoft.Data.SqlClient", exception.Message, StringComparison.Ordinal);
		Assert.Contains("The database 'default'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void MalformedConnectionString_FailsStartup()
	{
		var services = new ServiceCollection();
		services.AddXData("reporting", data => data.UseSqlite("Data Source=x.db;Bogus Keyword=1"));
		using ServiceProvider provider = services.BuildServiceProvider();

		OptionsValidationException exception = Assert.Throws<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
		Assert.Contains("'reporting'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void ValidDatabase_PassesStartup_AndValidationCanBeTurnedOff()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString));
		services.AddXData("off", data => data.UseSqlServer("Server=db.example").ValidateOnStart(false));
		using ServiceProvider provider = services.BuildServiceProvider();

		provider.GetRequiredService<IStartupValidator>().Validate();
	}

	[Fact]
	public async Task HealthCheck_PingsTheDatabase()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXData(data => data.UseSqlite(database.ConnectionString));
		services.AddXData("broken", data => data.UseSqlite("Data Source=/no/such/directory/x.db;Mode=ReadOnly").ValidateOnStart(false));
		services.AddXDataHealthCheck();
		services.AddXDataHealthCheck("broken-db", databaseKey: "broken");
		await using ServiceProvider provider = services.BuildServiceProvider();

		HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

		Assert.Equal(HealthStatus.Healthy, report.Entries["data"].Status);
		Assert.Equal(HealthStatus.Unhealthy, report.Entries["broken-db"].Status);
		Assert.NotNull(report.Entries["broken-db"].Exception);
	}

	[Fact]
	public void EveryMisconfiguredDatabase_IsReported()
	{
		var services = new ServiceCollection();
		services.AddXData("first", data => data.UseSqlite("Data Source=x.db;Bogus Keyword=1"));
		services.AddXData("second", data => data.UseSqlServer("Server=db.example"));
		using ServiceProvider provider = services.BuildServiceProvider();

		AggregateException aggregate = Assert.Throws<AggregateException>(provider.GetRequiredService<IStartupValidator>().Validate);
		string messages = string.Join('|', aggregate.InnerExceptions.Select(e => e.Message));
		Assert.Contains("'first'", messages, StringComparison.Ordinal);
		Assert.Contains("'second'", messages, StringComparison.Ordinal);
	}

	[Fact]
	public void Validation_OpensNoConnection()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite("Data Source=/no/such/directory/x.db;Mode=ReadOnly"));
		using ServiceProvider provider = services.BuildServiceProvider();

		provider.GetRequiredService<IStartupValidator>().Validate();
	}

	[Fact]
	public void MissingConnectionStringName_IsReportedWithTheDatabase()
	{
		var services = new ServiceCollection();
		services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
		services.AddXData("cfg", data => data.UseConnectionStringName("absent"));
		using ServiceProvider provider = services.BuildServiceProvider();

		OptionsValidationException exception = Assert.Throws<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
		Assert.Contains("'cfg'", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task HealthCheck_UnregisteredProvider_IsUnhealthy_NotAThrow()
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXData(data => data.UseSqlServer("Server=db.example").ValidateOnStart(false));
		services.AddXDataHealthCheck();
		services.AddXDataHealthCheck("wrong-key", databaseKey: "nope");
		await using ServiceProvider provider = services.BuildServiceProvider();

		HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

		Assert.Equal(HealthStatus.Unhealthy, report.Entries["data"].Status);
		Assert.Equal(HealthStatus.Unhealthy, report.Entries["wrong-key"].Status);
	}

	[Fact]
	public async Task HealthCheck_UsesTheDatabasesDialectDefinition()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).UseSqlDialect(new FailingPingDialect()));
		services.AddXDataHealthCheck(failureStatus: HealthStatus.Degraded, timeout: TimeSpan.FromSeconds(30));
		await using ServiceProvider provider = services.BuildServiceProvider();

		HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

		// The custom ping is not valid SQL: only a check that runs it reports the failure.
		Assert.Equal(HealthStatus.Degraded, report.Entries["data"].Status);
	}

	[Fact]
	public async Task HealthCheck_CancelledToken_Throws()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXData(data => data.UseSqlite(database.ConnectionString));
		services.AddXDataHealthCheck();
		await using ServiceProvider provider = services.BuildServiceProvider();
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(cancelled.Token));
	}

	[Fact]
	public void DialectDefinition_OfAnotherDatabase_FailsStartup()
	{
		var services = new ServiceCollection();
		services.AddXData("mixed", data => data.UseSqlite("Data Source=x.db").UseSqlDialect(SqlDialectDefinition.PostgreSql));
		using ServiceProvider provider = services.BuildServiceProvider();

		OptionsValidationException exception = Assert.Throws<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
		Assert.Contains("'mixed'", exception.Message, StringComparison.Ordinal);
		Assert.Contains("writes PostgreSql", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task HealthCheck_DialectDefinitionOfAnotherDatabase_ReportsTheFailureStatus()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).UseSqlDialect(SqlDialectDefinition.PostgreSql).ValidateOnStart(false));
		services.AddXDataHealthCheck(failureStatus: HealthStatus.Degraded);
		await using ServiceProvider provider = services.BuildServiceProvider();

		HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();

		Assert.Equal(HealthStatus.Degraded, report.Entries["data"].Status);
		Assert.Contains("writes PostgreSql", report.Entries["data"].Description, StringComparison.Ordinal);
	}

	private sealed class FailingPingDialect : SqliteDialect
	{
		public override string PingCommandText => "NOT VALID SQL";
	}
}
