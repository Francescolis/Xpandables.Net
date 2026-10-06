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

using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides high-performance structured log messages for the Result middleware pipeline.
/// </summary>
/// <remarks>Shared by <see cref="ResultMiddleware"/>, <see cref="ResultEndpointFilter"/> and the MVC result filter
/// (Xpandables.AspNetCore.Mvc). All messages use the <c>"ResultMiddleware"</c> category name.</remarks>
internal static partial class ResultLog
{
	internal const string CategoryName = "ResultMiddleware";

	/// <summary>Logs the failure <paramref name="result"/> answered to the request: its exception, or every error.</summary>
	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The argument is built under IsEnabled(LogLevel.Warning), the level LogResultFailure declares; the analyzer does not read the level of a source-generated log method.")]
	internal static void Failure(ILogger logger, HttpContext context, Result result)
	{
		// The message renders the exception or every error: built only when it will be written.
		if (logger.IsEnabled(LogLevel.Warning))
		{
			LogResultFailure(
				logger,
				context.Request.Method,
				context.Request.Path,
				result.StatusCode,
				result.Exception?.ToString() ?? (result.HasErrors ? result.Errors.ToString() : string.Empty));
		}
	}

	[LoggerMessage(
		EventId = 1,
		Level = LogLevel.Warning,
		Message = "Request {Method} {Path} produced a failure result: {StatusCode} — {ErrorMessage}")]
	internal static partial void LogResultFailure(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode,
		string? errorMessage);

	[LoggerMessage(
		EventId = 2,
		Level = LogLevel.Error,
		Message = "Unhandled exception in request {Method} {Path}")]
	internal static partial void LogUnhandledException(
		ILogger logger,
		string method,
		string path,
		Exception exception);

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
