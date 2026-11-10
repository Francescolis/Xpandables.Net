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
using System.Diagnostics;
using System.Net;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Mvc.Filters;

/// <summary>
/// An ASP.NET Core result filter that writes a <see cref="Result"/> returned by a controller action: its status,
/// location and headers, then its value or its problem details. The result's status wins over the action result's own
/// (<c>Ok(Result.Created(order))</c> answers 201).
/// </summary>
/// <remarks>It acts on an <see cref="ObjectResult"/> whose value is a <see cref="Result"/> and leaves any other action
/// result alone. The headers are written by the registered <see cref="IResultHeaderWriter"/>, or by
/// <see cref="ResultHeaderWriter"/> when none is registered. A failure is logged as the minimal API path logs it, in
/// the <c>ResultMiddleware</c> category: a 4xx at Information (error keys only), a 5xx at Error with its exception. As an
/// <see cref="IAsyncAlwaysRunResultFilter"/>, it runs even when
/// another filter short-circuits the action. <c>AddXControllerResultMvcOptions()</c> registers it as a global
/// filter.</remarks>
public sealed class ControllerResultFilter : IAsyncAlwaysRunResultFilter
{
	/// <inheritdoc/>
	/// <remarks>A failure (4xx, 5xx) becomes problem details with its status, as on the minimal API path; a success with a
	/// value and a status that carries a body (a 2xx other than 204) is written as that value, with the result's status;
	/// any other result becomes an empty response with its status (a redirect with its <c>Location</c>). A 499 on a request
	/// that was not aborted is a 500. The <see cref="Result"/> envelope itself is never serialized.</remarks>
	public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		if (context.Result is ObjectResult { Value: Result returned } objectResult)
		{
			HttpContext httpContext = context.HttpContext;

			// A 499 the request did not cause is a server failure, as on the minimal API path.
			Result result = returned.StatusCode == HttpResultContext.ClientClosedRequest && !httpContext.RequestAborted.IsCancellationRequested
				? HttpResultContext.AsServerFailure(returned, httpContext)
				: returned;

			// Nothing the action set before failing goes out with the failure, as on the minimal API path.
			if (result.IsFailure && !httpContext.Response.HasStarted)
			{
				httpContext.Response.Clear();
			}

			await ResultFailureWriter
				.HeaderWriter(httpContext)
				.WriteAsync(httpContext, result)
				.ConfigureAwait(false);

			int statusCode = (int)result.StatusCode;
			ILogger? logger = httpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(ResultLog.CategoryName);

			if (result.IsFailure)
			{
				if (logger is not null)
				{
					ResultLog.Failure(logger, httpContext, result, result.Exception);
				}

				context.Result = new ObjectResult(ToProblemDetails(httpContext, result))
				{
					StatusCode = statusCode
				};
				await next().ConfigureAwait(false);
				return;
			}

			LogCompleted(logger, httpContext, result);

			if (ResultHeaderWriter.CarriesBody(result) && result.GetObjectValue() is { } value)
			{
				// The result's status, not the action result's own: Ok(Result.Created(order)) answers 201.
				objectResult.Value = value;
				objectResult.StatusCode = statusCode;
			}
			else
			{
				// No body: a success without a value, a 204, a redirect (its Location written above) or a 304.
				context.Result = new StatusCodeResult(statusCode);
			}
		}

		await next().ConfigureAwait(false);
	}

	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The argument is built under IsEnabled(LogLevel.Debug), the level LogResultCompleted declares; the analyzer does not read the level of a source-generated log method.")]
	private static void LogCompleted(ILogger? logger, HttpContext httpContext, Result result)
	{
		// The path is converted to text only when the message is written.
		if (logger is not null && logger.IsEnabled(LogLevel.Debug))
		{
			ResultLog.LogResultCompleted(logger, httpContext.Request.Method, httpContext.Request.Path, result.StatusCode);
		}
	}

	/// <summary>
	/// The problem details of <paramref name="result"/>, finished as the minimal API path finishes them: a
	/// <c>traceId</c>, then the application's <see cref="ProblemDetailsOptions.CustomizeProblemDetails"/>.
	/// </summary>
	/// <remarks>A 4xx failure carrying errors (in development, also a 4xx carrying an exception, listed under
	/// <c>exception</c>) is MVC's <see cref="ValidationProblemDetails"/>, filled directly, which MVC's
	/// XML formatters write (they wrap it and <see cref="ProblemDetails"/> only); it serializes to the same JSON as
	/// <see cref="HttpValidationProblemDetails"/>, which AspNetCore.Net uses for Native AOT, a concern MVC does not
	/// have.</remarks>
	private static ProblemDetails ToProblemDetails(HttpContext httpContext, Result result)
	{
		ProblemDetails problem = result.ToProblemDetails<ValidationProblemDetails>(httpContext);

		_ = problem.Extensions.TryAdd("traceId", Activity.Current?.Id ?? httpContext.TraceIdentifier);

		if (httpContext.RequestServices.GetService<IOptions<ProblemDetailsOptions>>()?.Value.CustomizeProblemDetails is { } customize)
		{
			customize(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = result.Exception });
		}

		return problem;
	}
}
