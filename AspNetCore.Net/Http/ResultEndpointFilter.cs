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
/// Provides an endpoint filter that writes a <see cref="Result"/> returned by a minimal API endpoint.
/// </summary>
/// <remarks>A failure (4xx, 5xx) is written as problem details and <see cref="Results.Empty"/> is returned; any other
/// result has its status, location and headers written, then its value is returned when its status carries a body (a 2xx
/// other than 204), else <see cref="Results.Empty"/>: a redirect, a 304 and a 204 have no body. Any other return value
/// passes through unchanged. A 499 result on a request that was not aborted is written as 500. A request whose parameter
/// binding failed (a route, query or header value that does not parse, a missing required parameter: the framework sets
/// a 4xx status and runs the filters without the handler when <c>RouteHandlerOptions.ThrowOnBadRequest</c> is false, the
/// default outside development) is written as problem details with that status. Added by
/// <c>WithXResultSupport()</c>.</remarks>
public sealed class ResultEndpointFilter : IEndpointFilter
{
	private readonly ILogger _logger;
	private readonly IProblemDetailsService? _problemDetailsService;

	/// <summary>
	/// Initializes a new instance of the <see cref="ResultEndpointFilter"/> class.
	/// </summary>
	/// <param name="loggerFactory">The logger factory used to create a logger with the
	/// <c>"ResultMiddleware"</c> category name.</param>
	/// <param name="problemDetailsService">The problem details service; when none is registered the problem details are
	/// written as JSON.</param>
	public ResultEndpointFilter(ILoggerFactory loggerFactory, IProblemDetailsService? problemDetailsService = null)
	{
		ArgumentNullException.ThrowIfNull(loggerFactory);

		_logger = loggerFactory.CreateLogger(ResultLog.CategoryName);
		_problemDetailsService = problemDetailsService;
	}

	/// <inheritdoc/>
	/// <remarks>An endpoint that completes at once is written without a state machine. A failed endpoint is handed back to
	/// the pipeline as it is: awaited here, its exception would be rethrown, and its stack trace captured, once more on
	/// its way to the result middleware. An exception thrown while the call runs synchronously (by <paramref name="next"/>
	/// itself, or by the writers of an endpoint that completed at once) propagates from the call, not from the returned
	/// task; the endpoint pipeline awaits the filter, so it sees the same exception either way.</remarks>
	public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		// A route, query or header value that does not parse, or a missing required parameter: with ThrowOnBadRequest
		// false (the default outside development) the framework sets the status and runs the filters without the
		// handler. The arguments may be partly bound, so nothing reads them: the failure is written here, as the
		// BadHttpRequestException that development throws is.
		if (context.HttpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
		{
			return WriteBindingFailureAsync(context.HttpContext);
		}

		ValueTask<object?> pending = next(context);
		if (pending.IsCompletedSuccessfully)
		{
			return WriteAsync(context.HttpContext, pending.Result);
		}

		// Never IsCompleted: an endpoint that succeeds after the look above would have its raw result sent as a 200.
		return pending.IsFaulted || pending.IsCanceled ? pending : AwaitThenWriteAsync(context.HttpContext, pending);
	}

	/// <summary>Writes the parameter-binding failure the framework set as the response status: problem details with the
	/// status and its texts, as <see cref="ResultExtensions.ToResult(BadHttpRequestException, HttpContext)"/> writes a
	/// failure whose message names no parameter outside development.</summary>
	private ValueTask<object?> WriteBindingFailureAsync(HttpContext httpContext)
	{
		if (httpContext.Response.HasStarted)
		{
			return new ValueTask<object?>(Results.Empty);
		}

		var statusCode = (HttpStatusCode)httpContext.Response.StatusCode;
		IHttpStatusCodeExtension texts = HttpResultContext.StatusCodeExtension(httpContext);

		return WriteAsync(
			httpContext,
			Result.Failure(statusCode)
				.WithTitle(texts.GetTitle(statusCode))
				.WithDetail(texts.GetDetail(statusCode)));
	}

	private async ValueTask<object?> AwaitThenWriteAsync(HttpContext httpContext, ValueTask<object?> pending) =>
		await WriteAsync(httpContext, await pending.ConfigureAwait(false)).ConfigureAwait(false);

	/// <summary>Writes a result returned by the endpoint and returns what the endpoint sends: a success's value (or
	/// <see cref="Results.Empty"/>), <see cref="Results.Empty"/> after a failure's problem details; any other value as
	/// it is.</summary>
	private ValueTask<object?> WriteAsync(HttpContext httpContext, object? objectResult)
	{
		if (objectResult is not Result result)
		{
			return new ValueTask<object?>(objectResult);
		}

		// A 499 the request did not cause (an application token cancelled the work) is a server failure, as the result
		// middleware answers it; to an aborted request it is kept, though no one reads it.
		if (result.StatusCode == HttpResultContext.ClientClosedRequest && !httpContext.RequestAborted.IsCancellationRequested)
		{
			result = HttpResultContext.AsServerFailure(result, httpContext);
		}

		if (result.IsFailure)
		{
			ResultLog.Failure(_logger, httpContext, result, result.Exception);

			Task writing = ResultFailureWriter.WriteAsync(httpContext, result, result.Exception, _problemDetailsService);
			return writing.IsCompletedSuccessfully
				? new ValueTask<object?>(Results.Empty)
				: AwaitFailureAsync(writing);
		}

		Task headers = ResultFailureWriter.HeaderWriter(httpContext).WriteAsync(httpContext, result);
		return headers.IsCompletedSuccessfully
			? new ValueTask<object?>(Completed(httpContext, result))
			: AwaitSuccessAsync(headers, httpContext, result);
	}

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The argument is built under IsEnabled(LogLevel.Debug), the level LogResultCompleted declares; the analyzer does not read the level of a source-generated log method.")]
	private object Completed(HttpContext httpContext, Result result)
	{
		// The path is converted to text only when the message is written.
		if (_logger.IsEnabled(LogLevel.Debug))
		{
			ResultLog.LogResultCompleted(
				_logger,
				httpContext.Request.Method,
				httpContext.Request.Path,
				result.StatusCode);
		}

		return ResultHeaderWriter.CarriesBody(result) && result.GetObjectValue() is { } value ? value : Results.Empty;
	}

	private async ValueTask<object?> AwaitSuccessAsync(Task headers, HttpContext httpContext, Result result)
	{
		await headers.ConfigureAwait(false);
		return Completed(httpContext, result);
	}

	private static async ValueTask<object?> AwaitFailureAsync(Task writing)
	{
		await writing.ConfigureAwait(false);
		return Results.Empty;
	}
}
