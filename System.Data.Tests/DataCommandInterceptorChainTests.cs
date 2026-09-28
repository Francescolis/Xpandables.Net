using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>S5: every registered interceptor runs, in order, isolated from the others and from the command.</summary>
public sealed class DataCommandInterceptorChainTests
{
	public sealed class CallLog
	{
		public List<string> Calls { get; } = [];
	}

	private sealed class Recording(string name, CallLog log) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			log.Calls.Add($"{name}:executing");
			return ValueTask.CompletedTask;
		}

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			log.Calls.Add($"{name}:executed");
			return ValueTask.CompletedTask;
		}
	}

	private sealed class Throwing(Exception exception) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) => throw exception;
	}

	public sealed class FirstInterceptor(CallLog log) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			log.Calls.Add("first");
			return ValueTask.CompletedTask;
		}
	}

	public sealed class SecondInterceptor(CallLog log) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			log.Calls.Add("second");
			return ValueTask.CompletedTask;
		}
	}

	private sealed class CapturingLogger : ILogger<DataCommandInterceptorChain>
	{
		public List<(LogLevel Level, EventId EventId)> Entries { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Entries.Add((logLevel, eventId));
	}

	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	private static readonly DataCommandContext Context = new("SELECT 1", [], DataCommandOperationType.Reader, "Note");

	[Fact]
	public async Task Chain_RunsInRegistrationOrder()
	{
		var log = new CallLog();
		var chain = new DataCommandInterceptorChain([new Recording("a", log), new Recording("b", log)]);

		await chain.CommandExecutingAsync(Context);
		await chain.CommandExecutedAsync(Context, TimeSpan.Zero, 1);

		Assert.Equal(["a:executing", "b:executing", "a:executed", "b:executed"], log.Calls);
	}

	[Fact]
	public async Task ThrowingInterceptor_IsLogged_NextStillRuns_ResultUnchanged()
	{
		await using SqliteDb db = await CreateAsync();
		var log = new CallLog();
		var logger = new CapturingLogger();
		var chain = new DataCommandInterceptorChain([new Throwing(new InvalidOperationException("boom")), new Recording("next", log)], logger);

		int inserted = await db.Repository<Note>(chain).InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(1, inserted);
		Assert.Contains("next:executing", log.Calls);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.EventId.Id == 10);
	}

	[Fact]
	public async Task CancelledInterceptor_IsLoggedAtDebug()
	{
		var logger = new CapturingLogger();
		var chain = new DataCommandInterceptorChain([new Throwing(new OperationCanceledException())], logger);

		await chain.CommandExecutingAsync(Context);

		(LogLevel level, EventId eventId) = Assert.Single(logger.Entries);
		Assert.Equal((LogLevel.Debug, 11), (level, eventId.Id));
	}

	[Fact]
	public async Task AddInterceptor_Adds_NotReplaces()
	{
		await using SqliteDb db = await CreateAsync();
		var services = new ServiceCollection();
		services.AddSingleton<CallLog>();
		services.AddSingleton(db.Scope);
		services.AddSingleton(db.Accessor);
		services.AddXDataCommandInterceptor<FirstInterceptor>();
		services.AddXDataCommandInterceptor<SecondInterceptor>();
		services.AddXDataRepository<Note>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		await provider.GetRequiredService<IDataRepository<Note>>().InsertAsync(new Note { Id = 1, Text = "a" });

		Assert.Equal(["first", "second"], provider.GetRequiredService<CallLog>().Calls);
	}

	[Fact]
	public async Task EmptyChain_RunsTheCommand()
	{
		await using SqliteDb db = await CreateAsync();

		Assert.Equal(1, await db.Repository<Note>(new DataCommandInterceptorChain([])).InsertAsync(new Note { Id = 1, Text = "a" }));
	}
}
