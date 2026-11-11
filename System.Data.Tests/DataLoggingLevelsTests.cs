using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Success at Debug, failure at Error without parameter values unless sensitive logging is on.</summary>
public sealed class DataLoggingLevelsTests
{
	private static readonly DataCommandContext Context = new(
		"UPDATE Notes SET Text = @p0 WHERE Id = @p1",
		[new SqlParameter { Name = "p0", Value = "secret" }, new SqlParameter { Name = "p1", Value = 7 }],
		DataCommandOperationType.NonQuery,
		"Note");

	private static (DataLoggingCommandInterceptor Interceptor, CapturingLoggerProvider Logs, ILoggerFactory Factory) Create(
		bool sensitive,
		TimeSpan? slow = null)
	{
		var logs = new CapturingLoggerProvider();
		ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
		var interceptor = new DataLoggingCommandInterceptor(
			factory,
			Options.Create(new DataCommandInterceptorOptions { EnableSensitiveDataLogging = sensitive, SlowCommandThreshold = slow }));
		return (interceptor, logs, factory);
	}

	[Fact]
	public async Task Success_IsDebug()
	{
		(DataLoggingCommandInterceptor interceptor, CapturingLoggerProvider logs, ILoggerFactory factory) = Create(sensitive: false);
		using (factory)
		{
			await interceptor.CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(3), 1);
		}

		var entry = Assert.Single(logs.Entries);
		Assert.Equal((LogLevel.Debug, 2), (entry.Level, entry.EventId.Id));
	}

	[Fact]
	public async Task Slow_StaysAWarning_WithoutValues()
	{
		(DataLoggingCommandInterceptor interceptor, CapturingLoggerProvider logs, ILoggerFactory factory) =
			Create(sensitive: false, slow: TimeSpan.FromMilliseconds(1));
		using (factory)
		{
			await interceptor.CommandExecutedAsync(Context, TimeSpan.FromMilliseconds(30), 1);
		}

		var entry = Assert.Single(logs.Entries);
		Assert.Equal((LogLevel.Warning, 3), (entry.Level, entry.EventId.Id));
		Assert.DoesNotContain("secret", entry.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Failure_IsAnError_WithTheParameterNamesOnly()
	{
		(DataLoggingCommandInterceptor interceptor, CapturingLoggerProvider logs, ILoggerFactory factory) = Create(sensitive: false);
		using (factory)
		{
			await interceptor.CommandFailedAsync(Context, TimeSpan.FromMilliseconds(3), new InvalidOperationException("failed"));
		}

		var entry = Assert.Single(logs.Entries);
		Assert.Equal((LogLevel.Error, 4), (entry.Level, entry.EventId.Id));
		Assert.NotNull(entry.Exception);
		Assert.Contains("Parameters: [p0, p1]", entry.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("secret", entry.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Failure_WithSensitiveLogging_HasTheValues()
	{
		(DataLoggingCommandInterceptor interceptor, CapturingLoggerProvider logs, ILoggerFactory factory) = Create(sensitive: true);
		using (factory)
		{
			await interceptor.CommandFailedAsync(Context, TimeSpan.FromMilliseconds(3), new InvalidOperationException("failed"));
		}

		Assert.Contains("p0='secret'", Assert.Single(logs.Entries).Message, StringComparison.Ordinal);
	}
}
