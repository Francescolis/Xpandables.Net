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
using System.Results;

using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides middleware for handling exceptions in minimal API endpoints by converting them into standardized HTTP
/// problem details responses.
/// </summary>
/// <remarks>This middleware should be registered in the application's request pipeline to ensure that unhandled
/// exceptions are consistently translated into problem details responses, provided the HTTP response has not already
/// started. An exception is logged by the status it is answered with: a 4xx at Information, a 5xx at Error; an exception
/// answered with a status that is not a failure (a redirect the application's mapper chose) is not logged.</remarks>
public sealed class ResultMiddleware : IMiddleware
{
	private readonly ILogger _logger;
	private readonly IProblemDetailsService? _problemDetailsService;

	/// <summary>
	/// Initializes a new instance of the <see cref="ResultMiddleware"/> class.
	/// </summary>
	/// <param name="loggerFactory">The logger factory used to create a logger with the
	/// <c>"ResultMiddleware"</c> category name.</param>
	/// <param name="problemDetailsService">The problem details service; when none is registered the problem details are
	/// written as JSON.</param>
	public ResultMiddleware(ILoggerFactory loggerFactory, IProblemDetailsService? problemDetailsService = null)
	{
		ArgumentNullException.ThrowIfNull(loggerFactory);

		_logger = loggerFactory.CreateLogger(ResultLog.CategoryName);
		_problemDetailsService = problemDetailsService;
	}

	/// <inheritdoc/>
	public async Task InvokeAsync(HttpContext context, RequestDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		try
		{
			await next(context).ConfigureAwait(false);
		}
		catch (Exception exception)
			when (exception is OperationCanceledException or IOException && context.RequestAborted.IsCancellationRequested)
		{
			// The client is gone (a reset surfaces as an IOException while reading the body): there is no one to answer.
			throw;
		}
		catch (Exception exception)
			when (!context.Response.HasStarted)
		{
			Result result = HttpResultContext.ToResult(exception, context);
			ResultLog.Failure(_logger, context, result, exception);

			await ResultFailureWriter
				.WriteAsync(context, result, exception, _problemDetailsService)
				.ConfigureAwait(false);
		}
	}

}
