using Microsoft.AspNetCore.Mvc.Testing;

using Testcontainers.PostgreSql;

namespace Social.Api.Tests;

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;

/// <summary>The API on a PostgreSQL container, shared by the API tests (each test uses its own users).</summary>
public sealed class ApiFixture : IAsyncLifetime
{
	private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:17-alpine").Build();
	private WebApplicationFactory<Program>? _factory;

	public string ConnectionString => _database.GetConnectionString();

	public HttpClient CreateClient() => _factory!.CreateClient();

	public IServiceProvider Services => _factory!.Services;

	public async Task InitializeAsync()
	{
		await _database.StartAsync();
		Environment.SetEnvironmentVariable("ConnectionStrings__Social", ConnectionString);
		Environment.SetEnvironmentVariable("Security__JwtKey", "tests-only-signing-key-of-at-least-32-bytes");
		Environment.SetEnvironmentVariable("Security__PasswordIterations", "1000");
		Environment.SetEnvironmentVariable("Scheduler__SchedulerFrequency", "1000");
		_factory = new WebApplicationFactory<Program>();
		_ = _factory.Server;
	}

	public async Task DisposeAsync()
	{
		if (_factory is not null)
		{
			await _factory.DisposeAsync();
		}

		await _database.DisposeAsync();
	}
}
