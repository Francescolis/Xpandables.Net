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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Writes a failed <see cref="Result"/> as an HTTP response: its status and headers, then a problem details body.
/// </summary>
/// <remarks>
/// <para>Before writing, the response is cleared (<c>HttpResponse.Clear()</c>) when it has not started: the
/// headers the endpoint set, its status and its buffered body do not go out with the failure. Headers set again when
/// the response starts (<see cref="HttpResponse.OnStarting(Func{Task})"/>, as the correlation header is) are kept.</para>
/// <para>Shared by the result endpoint filter, the result middleware and the endpoint validator, so a failure is
/// rendered the same way wherever it is produced.</para>
/// <para>The header writer is resolved from the request, and falls back to <see cref="ResultHeaderWriter"/> when
/// none is registered: a missing registration never throws on the error path, where it would replace the error being
/// reported. The body goes through the registered <see cref="IProblemDetailsService"/>; when no writer
/// accepts the request (a client that accepts only <c>text/html</c>), the problem details are written as JSON
/// rather than throwing.</para>
/// </remarks>
internal static class ResultFailureWriter
{
	// The header writer used when none is registered: stateless, shared.
	private static readonly ResultHeaderWriter s_defaultHeaderWriter = new();

	/// <summary>The registered header writer, or <see cref="ResultHeaderWriter"/> when none is registered.</summary>
	/// <remarks>Shared with the MVC result filter (Xpandables.AspNetCore.Mvc).</remarks>
	internal static IResultHeaderWriter HeaderWriter(HttpContext context) =>
		context.RequestServices.GetService<IResultHeaderWriter>() ?? s_defaultHeaderWriter;

	internal static async Task WriteAsync(
		HttpContext context,
		Result result,
		Exception? exception,
		IProblemDetailsService? problemDetailsService = null)
	{
		// Nothing the endpoint set before failing goes out with the failure: its headers, its status, its buffered body.
		if (!context.Response.HasStarted)
		{
			context.Response.Clear();
		}

		await HeaderWriter(context).WriteAsync(context, result).ConfigureAwait(false);

		// Started, nothing more can be written; a status that is not a failure (an application mapping can answer an
		// exception with a redirect) has no problem details.
		if (context.Response.HasStarted || !result.IsFailure)
		{
			return;
		}

		Mvc.ProblemDetails problemDetails = result.ToProblemDetails(context);

		problemDetailsService ??= context.RequestServices.GetService<IProblemDetailsService>();

		if (problemDetailsService is not null
			&& await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
			{
				HttpContext = context,
				ProblemDetails = problemDetails,
				Exception = exception
			}).ConfigureAwait(false))
		{
			return;
		}

		// The framework's problem result writes the body as JSON when no problem details writer accepts it.
		await TypedResults.Problem(problemDetails).ExecuteAsync(context).ConfigureAwait(false);
	}
}

/// <summary>
/// A failed <see cref="Result"/> as an <see cref="IResult"/>: executing it writes the failure response.
/// </summary>
/// <remarks>Returned by the endpoint validator, so that a validation failure is a complete response whatever the
/// order of the endpoint filters: a bare <see cref="Result"/> returned by an outer validation filter would never reach
/// the result filter and would be serialized as is, with status 200.</remarks>
/// <param name="result">The failure to write.</param>
internal sealed class ResultFailureHttpResult(Result result) : IResult, IStatusCodeHttpResult
{
	/// <summary>The failure written by this result.</summary>
	public Result Result => result;

	/// <inheritdoc/>
	public int? StatusCode => (int)result.StatusCode;

	/// <inheritdoc/>
	public Task ExecuteAsync(HttpContext httpContext)
	{
		ArgumentNullException.ThrowIfNull(httpContext);

		// No other path logs this failure: the endpoint filter only sees a returned Result, not this IResult.
		if (httpContext.RequestServices.GetService<ILoggerFactory>() is { } loggers)
		{
			ResultLog.Failure(loggers.CreateLogger(ResultLog.CategoryName), httpContext, result, result.Exception);
		}

		return ResultFailureWriter.WriteAsync(httpContext, result, result.Exception);
	}
}
