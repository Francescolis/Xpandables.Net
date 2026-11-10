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
********************************************************************************/using System.Diagnostics;

using Microsoft.Extensions.Logging;

namespace System.Data;

/// <summary>
/// Runs every registered <see cref="IDataCommandInterceptor"/>, in registration order. Each call is isolated: an
/// interceptor that throws is logged and skipped, the next one still runs, and the command's outcome never changes.
/// </summary>
/// <remarks>
/// <para>The DI registrations (<c>AddXDataCommandInterceptor</c>) register this chain as the
/// <see cref="IDataCommandInterceptor"/> the repositories and units of work receive; the interceptors added are its
/// members.</para>
/// <para>A failure is logged with the interceptor's type, the operation and the entity — never the SQL text or
/// parameter values. A cancellation is logged at <see cref="LogLevel.Debug"/>. Without a logger, failures go to
/// <see cref="Trace"/>.</para>
/// </remarks>
[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
	Justification = "An interceptor observes a command: whatever it throws is logged and must not change the command's outcome.")]
public sealed partial class DataCommandInterceptorChain : IDataCommandInterceptor
{
	private readonly IDataCommandInterceptor[] _interceptors;
	private readonly ILogger<DataCommandInterceptorChain>? _logger;

	/// <summary>
	/// Initializes a chain over the given interceptors.
	/// </summary>
	/// <param name="interceptors">The interceptors, in the order they run.</param>
	/// <param name="logger">The logger for interceptor failures, or <see langword="null"/> to use <see cref="Trace"/>.</param>
	/// <param name="telemetry">The telemetry options of the database the chain belongs to, or <see langword="null"/>
	/// for the defaults.</param>
	/// <exception cref="ArgumentNullException"><paramref name="interceptors"/> is null.</exception>
	public DataCommandInterceptorChain(
		IEnumerable<IDataCommandInterceptor> interceptors,
		ILogger<DataCommandInterceptorChain>? logger = null,
		DataTelemetryOptions? telemetry = null)
	{
		ArgumentNullException.ThrowIfNull(interceptors);
		_interceptors = [.. interceptors];
		_logger = logger;
		Telemetry = telemetry ?? new DataTelemetryOptions();
	}

	/// <summary>
	/// Gets the telemetry options of the database this chain belongs to.
	/// </summary>
	public DataTelemetryOptions Telemetry { get; }

	/// <summary>Whether the chain has no interceptor: it observes nothing, it only carries the telemetry options.</summary>
	internal bool IsEmpty => _interceptors.Length == 0;

	/// <inheritdoc />
	public async ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
	{
		foreach (IDataCommandInterceptor interceptor in _interceptors)
		{
			try
			{
				await interceptor.CommandExecutingAsync(context, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				Report(interceptor, context, exception);
			}
		}
	}

	/// <inheritdoc />
	public async ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
	{
		foreach (IDataCommandInterceptor interceptor in _interceptors)
		{
			try
			{
				await interceptor.CommandExecutedAsync(context, duration, rowsAffected, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				Report(interceptor, context, exception);
			}
		}
	}

	/// <inheritdoc />
	public async ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
	{
		foreach (IDataCommandInterceptor interceptor in _interceptors)
		{
			try
			{
				await interceptor.CommandFailedAsync(context, duration, exception, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception failure)
			{
				Report(interceptor, context, failure);
			}
		}
	}

	private void Report(IDataCommandInterceptor interceptor, DataCommandContext context, Exception exception)
	{
		string name = interceptor.GetType().Name;
		if (_logger is null)
		{
			Trace.TraceWarning($"The command interceptor '{name}' failed on {context.OperationType} [{context.EntityTypeName}]: {exception}");
		}
		else if (exception is OperationCanceledException)
		{
			LogInterceptorCancelled(_logger, name, context.OperationType, context.EntityTypeName);
		}
		else
		{
			LogInterceptorFailed(_logger, name, context.OperationType, context.EntityTypeName, exception);
		}
	}

	[LoggerMessage(EventId = 10, Level = LogLevel.Warning,
		Message = "The command interceptor '{InterceptorName}' failed on {OperationType} [{EntityTypeName}]; the command is not affected.")]
	private static partial void LogInterceptorFailed(
		ILogger logger, string interceptorName, DataCommandOperationType operationType, string? entityTypeName, Exception exception);

	[LoggerMessage(EventId = 11, Level = LogLevel.Debug,
		Message = "The command interceptor '{InterceptorName}' was cancelled on {OperationType} [{EntityTypeName}].")]
	private static partial void LogInterceptorCancelled(
		ILogger logger, string interceptorName, DataCommandOperationType operationType, string? entityTypeName);
}
