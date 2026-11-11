using System.Data;

namespace System.Events.IntegrationTests.Support;

/// <summary>Runs an action once, just before the first command that matches, to interleave a competing writer.</summary>
internal sealed class CommandHook
{
	private Func<DataCommandContext, bool>? _match;
	private Func<Task>? _action;

	public void Once(Func<DataCommandContext, bool> match, Func<Task> action) => (_match, _action) = (match, action);

	public async ValueTask RunAsync(DataCommandContext context)
	{
		if (_match is { } match && match(context) && Interlocked.Exchange(ref _action, null) is { } action)
		{
			await action();
		}
	}

	public static bool IsUpdateOf(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);

	public static bool IsInsertInto(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);
}

internal sealed class HookInterceptor(CommandHook hook) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) => hook.RunAsync(context);

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}

/// <summary>Records the commands executed, for assertions on their text and parameters.</summary>
internal sealed class CommandRecorder
{
	private readonly List<DataCommandContext> _seen = [];

	public void Record(DataCommandContext context)
	{
		lock (_seen)
		{
			_seen.Add(context);
		}
	}

	public List<DataCommandContext> Where(Func<DataCommandContext, bool> match)
	{
		lock (_seen)
		{
			return [.. _seen.Where(match)];
		}
	}
}

internal sealed class RecordingInterceptor(CommandRecorder recorder) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		recorder.Record(context);
		return default;
	}

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}
