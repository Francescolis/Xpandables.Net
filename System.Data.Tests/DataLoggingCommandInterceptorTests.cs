using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Data.Tests;

/// <summary>
/// A successful command is logged at <see cref="DataCommandInterceptorOptions.ExecutedLogLevel"/> (Debug by default),
/// a slow one as a warning, and nothing is written at a level the logger does not want.
/// </summary>
public sealed class DataLoggingCommandInterceptorTests
{
	private static readonly DataCommandContext Context =
		new("SELECT 1", [], DataCommandOperationType.Scalar, "Entity");

	[Fact]
	public async Task ASuccessfulCommand_IsLoggedAtDebug_ByDefault()
	{
		RecordingLogger logger = new(LogLevel.Trace);

		await Interceptor(logger).CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(3), 1);

		(LogLevel level, EventId id, string _) = Assert.Single(logger.Entries);
		Assert.Equal(LogLevel.Debug, level);
		Assert.Equal(2, id.Id);
	}

	[Fact]
	public async Task TheLevelOfASuccessfulCommand_IsConfigurable()
	{
		RecordingLogger logger = new(LogLevel.Trace);

		await Interceptor(logger, o => o.ExecutedLogLevel = LogLevel.Information).CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(3), 1);

		Assert.Equal(LogLevel.Information, Assert.Single(logger.Entries).Level);
	}

	[Fact]
	public async Task ASlowCommand_IsAWarning_WhateverTheExecutedLevel()
	{
		RecordingLogger logger = new(LogLevel.Warning);

		await Interceptor(logger, o => o.SlowCommandThreshold = TimeSpan.FromMilliseconds(10))
			.CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(50), 1);

		(LogLevel level, EventId id, string _) = Assert.Single(logger.Entries);
		Assert.Equal(LogLevel.Warning, level);
		Assert.Equal(3, id.Id);
	}

	[Fact]
	public async Task NothingIsWritten_AtALevelTheLoggerDoesNotWant()
	{
		RecordingLogger logger = new(LogLevel.Information);

		DataLoggingCommandInterceptor interceptor = Interceptor(logger);
		await interceptor.CommandExecutingAsync(Context);
		await interceptor.CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(3), 1);

		Assert.Empty(logger.Entries);
	}

	[Fact]
	public async Task TheMessages_AreReadable()
	{
		RecordingLogger logger = new(LogLevel.Trace);

		await Interceptor(logger).CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(3), 1);

		Assert.DoesNotContain('�', Assert.Single(logger.Entries).Message);
	}

	private static DataLoggingCommandInterceptor Interceptor(RecordingLogger logger, Action<DataCommandInterceptorOptions>? configure = null)
	{
		DataCommandInterceptorOptions options = new();
		configure?.Invoke(options);
		return new DataLoggingCommandInterceptor(new SingleLoggerFactory(logger), Options.Create(options));
	}

	private sealed class SingleLoggerFactory(ILogger logger) : ILoggerFactory
	{
		public void AddProvider(ILoggerProvider provider) { }

		public ILogger CreateLogger(string categoryName) => logger;

		public void Dispose() { }
	}

	private sealed class RecordingLogger(LogLevel minimum) : ILogger
	{
		public List<(LogLevel Level, EventId Id, string Message)> Entries { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			if (IsEnabled(logLevel))
			{
				Entries.Add((logLevel, eventId, formatter(state, exception)));
			}
		}
	}
}
