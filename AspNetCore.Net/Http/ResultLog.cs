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
using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides high-performance structured log messages for the Result middleware pipeline.
/// </summary>
/// <remarks>Shared by <see cref="ResultMiddleware"/>, <see cref="ResultEndpointFilter"/> and the MVC result filter
/// (Xpandables.AspNetCore.Mvc). All messages use the <c>"ResultMiddleware"</c> category name. A client failure (4xx) is
/// information, logged without the values of its errors (they carry what the client sent); a server failure (5xx) is an
/// error, logged with its exception. Both are logged in a scope carrying the request's <c>CorrelationId</c> when it has
/// one.</remarks>
internal static partial class ResultLog
{
	internal const string CategoryName = "ResultMiddleware";

	private static readonly Func<ILogger, string, IDisposable?> CorrelationScope =
		LoggerMessage.DefineScope<string>("CorrelationId:{CorrelationId}");

	/// <summary>Logs the failure <paramref name="result"/> answered to the request: a 4xx at Information with its status and
	/// error keys (an empty key list when the failure carries no errors), a 5xx at Error with
	/// <paramref name="exception"/>. Any other status is not a failure and is not logged here.</summary>
	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The arguments are built under IsEnabled at the level each source-generated method declares; the analyzer does not read the level of a source-generated log method.")]
	internal static void Failure(ILogger logger, HttpContext context, Result result, Exception? exception)
	{
		int status = (int)result.StatusCode;
		if (status >= 500)
		{
			if (logger.IsEnabled(LogLevel.Error))
			{
				using IDisposable? scope = BeginFailureScope(logger, context);
				LogServerFailure(logger, context.Request.Method, context.Request.Path, result.StatusCode, exception);
			}
		}
		else if (status >= 400 && logger.IsEnabled(LogLevel.Information))
		{
			using IDisposable? scope = BeginFailureScope(logger, context);
			LogClientFailure(
				logger,
				context.Request.Method,
				context.Request.Path,
				result.StatusCode,
				result.HasErrors ? string.Join(", ", result.Errors.Select(static entry => entry.Key)) : string.Empty);
		}
	}

	// The log scope of a failure: the request's correlation id, when it has one.
	private static IDisposable? BeginFailureScope(ILogger logger, HttpContext context) =>
		context.RequestServices?.GetService<ICorrelationContextAccessor>()?.Current.CorrelationId is { } correlationId
			? CorrelationScope(logger, correlationId)
			: null;

	[LoggerMessage(
		EventId = 1,
		Level = LogLevel.Information,
		Message = "Request {Method} {Path} produced a client failure: {StatusCode} (error keys: {ErrorKeys})")]
	internal static partial void LogClientFailure(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode,
		string errorKeys);

	[LoggerMessage(
		EventId = 2,
		Level = LogLevel.Error,
		Message = "Request {Method} {Path} produced a server failure: {StatusCode}")]
	internal static partial void LogServerFailure(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode,
		Exception? exception);

	[LoggerMessage(
		EventId = 3,
		Level = LogLevel.Debug,
		Message = "Request {Method} {Path} completed with result status {StatusCode}")]
	internal static partial void LogResultCompleted(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode);
}
