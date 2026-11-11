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

		Exception exception = Assert.ThrowsAny<Exception>(provider.GetRequiredService<IStartupValidator>().Validate);
		Assert.Contains("Microsoft.Data.SqlClient", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void MalformedConnectionString_FailsStartup()
	{
		var services = new ServiceCollection();
		services.AddXData("reporting", data => data.UseSqlite("Data Source=x.db;Bogus Keyword=1"));
		using ServiceProvider provider = services.BuildServiceProvider();

		Exception exception = Assert.ThrowsAny<ArgumentException>(provider.GetRequiredService<IStartupValidator>().Validate);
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
}
