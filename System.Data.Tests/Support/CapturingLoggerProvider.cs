using Microsoft.Extensions.Logging;

namespace System.Data.Tests.Support;

/// <summary>Records every log entry of the loggers it creates.</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
	public List<(string Category, LogLevel Level, EventId EventId, string Message, Exception? Exception)> Entries { get; } = [];

	public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

	public void Dispose()
	{
	}

	private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state)
			where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			lock (owner.Entries)
			{
				owner.Entries.Add((category, logLevel, eventId, formatter(state, exception), exception));
			}
		}
	}
}
