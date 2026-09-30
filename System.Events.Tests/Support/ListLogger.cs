using Microsoft.Extensions.Logging;

namespace System.Events.Tests.Support;

/// <summary>A logger that keeps what it is given, for assertions on log levels and messages.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
	private readonly List<(LogLevel Level, string Message)> _entries = [];

	public IReadOnlyList<(LogLevel Level, string Message)> Entries
	{
		get
		{
			lock (_entries)
			{
				return [.. _entries];
			}
		}
	}

	public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

	public bool IsEnabled(LogLevel logLevel) => true;

	public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
	{
		lock (_entries)
		{
			_entries.Add((logLevel, formatter(state, exception)));
		}
	}
}
