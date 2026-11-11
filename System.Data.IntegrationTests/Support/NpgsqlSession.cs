using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

using Npgsql;

namespace System.Data.IntegrationTests.Support;

// A scope and a repository of marks over a data source that records what Npgsql sends.
internal sealed class NpgsqlSession : IAsyncDisposable
{
	private NpgsqlDataSource _dataSource = null!;
	private DataConnectionFactory _factory = null!;

	public NpgsqlLog Log { get; } = new();

	public IDataConnectionScope Scope { get; private set; } = null!;

	public DataRepository<Mark> Marks { get; private set; } = null!;

	public static async Task<NpgsqlSession> StartAsync(PostgreSqlFixture db)
	{
		await db.RecreateAsync("Marks", "CREATE TABLE \"Marks\" (\"Id\" integer PRIMARY KEY, \"Name\" text NOT NULL)");
		var session = new NpgsqlSession();
		var builder = new NpgsqlDataSourceBuilder(db.FullConnectionString);
		builder.UseLoggerFactory(session.Log);
		session._dataSource = builder.Build();
		session._factory = new DataConnectionFactory(session._dataSource, SqlDialect.PostgreSql);
		session.Scope = await new DataConnectionScopeFactory(session._factory).CreateScopeAsync();
		session.Marks = new DataRepository<Mark>(session.Scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper()));
		return session;
	}

	public async Task<long> CountAsync()
	{
		await using NpgsqlCommand count = _dataSource.CreateCommand("SELECT count(*) FROM \"Marks\"");
		return (long)(await count.ExecuteScalarAsync())!;
	}

	public async ValueTask DisposeAsync()
	{
		Marks.Dispose();
		await Scope.DisposeAsync();
		_factory.Dispose();
		await _dataSource.DisposeAsync();
	}
}

internal sealed class NpgsqlLog : ILoggerFactory, ILogger
{
	private readonly ConcurrentQueue<string> _messages = new();

	public IReadOnlyCollection<string> Messages => _messages;

	public void Clear() => _messages.Clear();

	// Every operation Npgsql sends is one user action: a command, a savepoint, a release, a commit. Returning the connection
	// to the pool is an empty user action (nothing between its start and its end): it sends nothing.
	public int RoundTrips
	{
		get
		{
			string[] messages = [.. _messages];
			int count = 0;
			for (int i = 0; i < messages.Length - 1; i++)
			{
				if (messages[i].StartsWith("StartUserAction", StringComparison.Ordinal)
					&& !messages[i + 1].StartsWith("EndUserAction", StringComparison.Ordinal))
				{
					count++;
				}
			}

			return count;
		}
	}

	public ILogger CreateLogger(string categoryName) => this;

	public void AddProvider(ILoggerProvider provider) { }

	public void Dispose() { }

	public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

	public bool IsEnabled(LogLevel logLevel) => true;

	public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
		_messages.Enqueue($"{eventId.Name}: {formatter(state, exception)}");
}
