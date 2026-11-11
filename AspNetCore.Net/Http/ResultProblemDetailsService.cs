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
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Mime;
using System.Results;


namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides an implementation of the IProblemDetailsService that writes problem details using a collection of
/// registered IProblemDetailsWriter instances.
/// </summary>
/// <remarks>Writers are evaluated in the order provided. The first writer that indicates it can handle the given
/// context is used to write the response. If no suitable writer is found, an exception is thrown when using WriteAsync.
/// This service is typically used to customize or extend how problem details are formatted and written in HTTP
/// responses.</remarks>
/// <param name="writers">The collection of IProblemDetailsWriter instances used to write problem details responses. Cannot be null.</param>
public sealed class ResultProblemDetailsService(IEnumerable<IProblemDetailsWriter> writers) : IProblemDetailsService
{
	private readonly IProblemDetailsWriter[] _writers = [.. writers];

	/// <inheritdoc/>
	public async ValueTask WriteAsync(ProblemDetailsContext context)
	{
		if (!await TryWriteAsync(context).ConfigureAwait(false))
		{
			throw new InvalidOperationException("Unable to find a registered `IProblemDetailsWriter` that can write to the given context.");
		}
	}

	/// <inheritdoc/>
	public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(context.ProblemDetails);
		ArgumentNullException.ThrowIfNull(context.HttpContext);

		// A caller-supplied ProblemDetails is authoritative, even when an Exception is also present — which is
		// exactly what ResultEndpointFilter and ResultMiddleware supply — so the status, title, detail,
		// extensions and validation errors computed from the Result are kept. The exception is only used when
		// nothing was supplied (see IsPopulated).
		if (context.Exception is not null && !IsPopulated(context.ProblemDetails))
		{
			Result result = HttpResultContext.ToResult(context.Exception, context.HttpContext);

			// A status that is not a failure (an application mapping can answer an exception with a redirect): its
			// status and headers, no problem details.
			if (!result.IsFailure)
			{
				await ResultFailureWriter.HeaderWriter(context.HttpContext)
					.WriteAsync(context.HttpContext, result)
					.ConfigureAwait(false);
				return true;
			}

			context.ProblemDetails = result.ToProblemDetails(context.HttpContext);
		}
		else
		{
			HttpStatusCode statusCode = (HttpStatusCode?)context.ProblemDetails.Status ?? HttpStatusCode.BadRequest;
			context.ProblemDetails.Status ??= (int)statusCode;

			// The status texts only for what is missing: problem details built from a result have both.
			if (context.ProblemDetails.Title is null || context.ProblemDetails.Detail is null)
			{
				IHttpStatusCodeExtension statusCodeExtension = HttpResultContext.StatusCodeExtension(context.HttpContext);
				context.ProblemDetails.Title ??= statusCodeExtension.GetTitle(statusCode);
				context.ProblemDetails.Detail ??= statusCodeExtension.GetDetail(statusCode);
			}

			// RFC 9457: both are URI references. 'instance' is the path alone (no HTTP verb, no query string,
			// which may carry tokens); 'type' is a status URI, present in every environment.
			context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
			context.ProblemDetails.Type ??= ResultExtensions.TypeUri(context.ProblemDetails.Status.Value);
		}

		context.HttpContext.Response.StatusCode = context.ProblemDetails.Status ?? StatusCodes.Status500InternalServerError;
		context.HttpContext.Response.ContentType ??= MediaTypeNames.Application.ProblemJson;
		context.HttpContext.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
		context.HttpContext.Response.Headers.Pragma = "no-cache";

		for (int i = 0; i < _writers.Length; i++)
		{
			IProblemDetailsWriter selectedWriter = _writers[i];
			if (selectedWriter.CanWrite(context))
			{
				await selectedWriter.WriteAsync(context).ConfigureAwait(false);
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Determines whether a <see cref="Mvc.ProblemDetails"/> already carries information worth preserving.
	/// </summary>
	/// <remarks>
	/// ASP.NET Core's own exception handling supplies a bare instance alongside the exception; a caller that
	/// derived one from a <see cref="Result"/> supplies a fully populated one. Only the former should be
	/// replaced. A status other than 500 is information — one the application chose, through
	/// <c>ExceptionHandlerOptions.StatusCodeSelector</c> or an <c>IExceptionHandler</c> — but 500 alone is not:
	/// ASP.NET Core's exception handler supplies it with every exception it did not map.
	/// </remarks>
	private static bool IsPopulated(Mvc.ProblemDetails problemDetails) =>
		problemDetails.Status is not null and not StatusCodes.Status500InternalServerError
		|| !string.IsNullOrEmpty(problemDetails.Title)
		|| !string.IsNullOrEmpty(problemDetails.Detail)
		|| problemDetails.Extensions.Count > 0
		|| problemDetails is HttpValidationProblemDetails { Errors.Count: > 0 };
}
