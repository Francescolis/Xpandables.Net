/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Data;

/// <summary>
/// Provides a default logging implementation of <see cref="IDataCommandInterceptor"/>
/// using structured <see cref="ILogger"/> output with <c>[LoggerMessage]</c> source generation.
/// </summary>
/// <remarks>
/// <para>
/// This interceptor is registered automatically by <c>AddXDataCommandInterceptor()</c>.
/// It logs command execution at the following levels:
/// <list type="bullet">
/// <item><see cref="LogLevel.Debug"/> - before execution (SQL text and parameter names) and after a
/// successful one (duration, rows).</item>
/// <item><see cref="LogLevel.Warning"/> - a success slower than
/// <see cref="DataCommandInterceptorOptions.SlowCommandThreshold"/>.</item>
/// <item><see cref="LogLevel.Error"/> - a failure (duration, parameter names - values only with
/// <see cref="DataCommandInterceptorOptions.EnableSensitiveDataLogging"/> - and the exception).</item>
/// </list>
/// </para>
/// <para>
/// Configure behavior via <see cref="DataCommandInterceptorOptions"/>:
/// <list type="bullet">
/// <item><see cref="DataCommandInterceptorOptions.EnableSensitiveDataLogging"/> - include parameter values in logs.</item>
/// <item><see cref="DataCommandInterceptorOptions.CategoryName"/> - custom log category.</item>
/// <item><see cref="DataCommandInterceptorOptions.SlowCommandThreshold"/> - slow command warning threshold.</item>
/// </list>
/// </para>
/// </remarks>
public sealed partial class DataLoggingCommandInterceptor : DataCommandInterceptor
{
	private static readonly string DefaultCategoryName = typeof(DataLoggingCommandInterceptor).FullName!;

	private readonly ILogger _logger;
	private readonly DataCommandInterceptorOptions _options;

	/// <summary>
	/// Initializes a new instance of the <see cref="DataLoggingCommandInterceptor"/> class.
	/// </summary>
	/// <param name="loggerFactory">The logger factory used to create a logger with the configured category name.</param>
	/// <param name="options">The interceptor options.</param>
	public DataLoggingCommandInterceptor(
		ILoggerFactory loggerFactory,
		IOptions<DataCommandInterceptorOptions> options)
	{
		ArgumentNullException.ThrowIfNull(loggerFactory);
		ArgumentNullException.ThrowIfNull(options);

		_options = options.Value;
		_logger = loggerFactory.CreateLogger(_options.CategoryName ?? DefaultCategoryName);
	}

	/// <inheritdoc />
	public override ValueTask CommandExecutingAsync(
		DataCommandContext context,
		CancellationToken cancellationToken = default)
	{
		if (_logger.IsEnabled(LogLevel.Debug))
		{
#pragma warning disable CA1873 // FormatParameters is guarded by IsEnabled check above
			LogCommandExecuting(
				_logger,
				context.OperationType,
				context.EntityTypeName,
				FormatParameters(context.Parameters),
				Text(context));
#pragma warning restore CA1873
		}

		return ValueTask.CompletedTask;
	}

	/// <inheritdoc />
	public override ValueTask CommandExecutedAsync(
		DataCommandContext context,
		TimeSpan duration,
		int? rowsAffected,
		CancellationToken cancellationToken = default)
	{
		TimeSpan? threshold = _options.SlowCommandThreshold;
		bool slow = threshold.HasValue && duration > threshold.GetValueOrDefault();
		if (slow)
		{
			if (_logger.IsEnabled(LogLevel.Warning))
			{
				LogCommandExecutedSlow(
					_logger,
					context.OperationType,
					context.EntityTypeName,
					duration.TotalMilliseconds,
					rowsAffected,
					threshold.GetValueOrDefault().TotalMilliseconds,
					Text(context));
			}

			return ValueTask.CompletedTask;
		}

		if (_logger.IsEnabled(LogLevel.Debug))
		{
			string text = Text(context);
			LogCommandExecuted(
				_logger,
				context.OperationType,
				context.EntityTypeName,
				duration.TotalMilliseconds,
				rowsAffected,
				text);
		}

		return ValueTask.CompletedTask;
	}

	/// <inheritdoc />
	public override ValueTask CommandFailedAsync(
		DataCommandContext context,
		TimeSpan duration,
		Exception exception,
		CancellationToken cancellationToken = default)
	{
		if (_logger.IsEnabled(LogLevel.Error))
		{
#pragma warning disable CA1873 // FormatParameters is guarded by IsEnabled check above
			LogCommandFailed(
				_logger,
				context.OperationType,
				context.EntityTypeName,
				duration.TotalMilliseconds,
				FormatParameters(context.Parameters),
				Text(context),
				exception);
#pragma warning restore CA1873
		}

		return ValueTask.CompletedTask;
	}

	// A procedure is named as such; SQL text is logged as is (no allocation).
	private static string Text(in DataCommandContext context) =>
		context.CommandType is CommandType.StoredProcedure ? $"StoredProcedure {context.CommandText}" : context.CommandText;

	private string FormatParameters(IReadOnlyList<SqlParameter> parameters)
	{
		if (parameters.Count == 0)
		{
			return string.Empty;
		}

		var sb = new StringBuilder();

		for (int i = 0; i < parameters.Count; i++)
		{
			if (i > 0)
			{
				sb.Append(", ");
			}

			SqlParameter param = parameters[i];

			if (param.Kind is not SqlParameterKind.Scalar)
			{
				// A set-valued parameter can carry thousands of elements. Enumerating them would turn
				// one log line into megabytes, so only its shape is reported — regardless of the
				// sensitive-data setting, since the count and type name are not the data.
				sb.Append(param.Name)
					.Append("=<")
					.Append(param.Kind == SqlParameterKind.TableValued ? $"TVP {param.TypeName}" : "array")
					.Append(", ")
					.Append(param.Values?.Count ?? 0)
					.Append(" values>");
			}
			else if (_options.EnableSensitiveDataLogging)
			{
				sb.Append(param.Name)
					.Append('=')
					.Append(param.Value is null or DBNull ? "NULL" : $"'{param.Value}'");
			}
			else
			{
				sb.Append(param.Name);
			}
		}

		return sb.ToString();
	}

	[LoggerMessage(
		EventId = 1,
		Level = LogLevel.Debug,
		Message = "Executing {OperationType} [{EntityTypeName}] - Parameters: [{Parameters}]\n{CommandText}")]
	private static partial void LogCommandExecuting(
		ILogger logger,
		DataCommandOperationType operationType,
		string? entityTypeName,
		string parameters,
		string commandText);

	[LoggerMessage(
		EventId = 2,
		Level = LogLevel.Debug,
		Message = "Executed {OperationType} [{EntityTypeName}] in {DurationMs:F1}ms - {RowsAffected} row(s) affected\n{CommandText}")]
	private static partial void LogCommandExecuted(
		ILogger logger,
		DataCommandOperationType operationType,
		string? entityTypeName,
		double durationMs,
		int? rowsAffected,
		string commandText);

	[LoggerMessage(
		EventId = 3,
		Level = LogLevel.Warning,
		Message = "Slow command {OperationType} [{EntityTypeName}] in {DurationMs:F1}ms (threshold: {ThresholdMs:F0}ms) - {RowsAffected} row(s) affected\n{CommandText}")]
	private static partial void LogCommandExecutedSlow(
		ILogger logger,
		DataCommandOperationType operationType,
		string? entityTypeName,
		double durationMs,
		int? rowsAffected,
		double thresholdMs,
		string commandText);

	[LoggerMessage(
		EventId = 4,
		Level = LogLevel.Error,
		Message = "Failed {OperationType} [{EntityTypeName}] after {DurationMs:F1}ms - Parameters: [{Parameters}]\n{CommandText}")]
	private static partial void LogCommandFailed(
		ILogger logger,
		DataCommandOperationType operationType,
		string? entityTypeName,
		double durationMs,
		string parameters,
		string commandText,
		Exception exception);
}
