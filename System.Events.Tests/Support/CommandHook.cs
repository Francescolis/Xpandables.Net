using System.Data;

namespace System.Events.Tests.Support;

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

	public static bool IsInsertInto(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);

	public static bool IsUpdateOf(DataCommandContext context, string table) =>
		context.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
		&& context.CommandText.Contains(table, StringComparison.Ordinal);
}

internal sealed class HookInterceptor(CommandHook hook) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) => hook.RunAsync(context);

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}

/// <summary>Records the commands executed, for assertions on round trips.</summary>
internal sealed class CommandCounter
{
	private readonly List<DataCommandContext> _seen = [];

	public void Reset()
	{
		lock (_seen)
		{
			_seen.Clear();
		}
	}

	public void Record(DataCommandContext context)
	{
		lock (_seen)
		{
			_seen.Add(context);
		}
	}

	public int Count(Func<DataCommandContext, bool> match)
	{
		lock (_seen)
		{
			return _seen.Count(match);
		}
	}
}

internal sealed class CountingInterceptor(CommandCounter counter) : IDataCommandInterceptor
{
	public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		counter.Record(context);
		return default;
	}

	public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

	public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
}
