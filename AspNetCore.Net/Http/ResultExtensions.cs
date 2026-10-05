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
using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;

using Microsoft.AspNetCore.Mvc;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides extension methods that turn a <see cref="BadHttpRequestException"/> into a <see cref="Result"/>, and a
/// <see cref="Result"/> into problem details.
/// </summary>
public static class ResultExtensions
{
	/// <summary>
	/// Converts a BadHttpRequestException to a <see cref="Result"/> representing a standardized HTTP bad request error
	/// response.
	/// </summary>
	/// <remarks>The result has the exception's status and the exception. When the message names the parameter
	/// (<c>"int id"</c>), the result carries one error keyed by its name (<c>id</c>), whose message is the exception
	/// message in development and the status detail elsewhere; the title and detail are the status texts. When it names
	/// none, the result carries no error, and its detail is the exception message in development and the status detail
	/// elsewhere: outside development neither the detail nor the per-parameter error carries the framework's message.
	/// The method resolves <see cref="IHttpStatusCodeExtension"/> from the request services to obtain
	/// localized or custom title and detail values. If the service is not registered, the default implementation is used.</remarks>
	/// <param name="exception">The BadHttpRequestException instance to convert. Cannot be null.</param>
	/// <param name="context">The current HTTP context used to resolve services. Cannot be null.</param>
	/// <returns>A result containing details about the bad HTTP request, including status code, error title, and error
	/// details.</returns>
	public static Result ToResult(this BadHttpRequestException exception, HttpContext context)
	{
		ArgumentNullException.ThrowIfNull(exception);
		ArgumentNullException.ThrowIfNull(context);

		IHttpStatusCodeExtension statusCodeExtension = HttpResultContext.StatusCodeExtension(context);
		bool isDevelopment = HttpResultContext.IsDevelopment(context);

		var statusCode = (HttpStatusCode)exception.StatusCode;

		try
		{
			int startParameterNameIndex = exception.Message
				.IndexOf('"', StringComparison.InvariantCulture) + 1;

			int endParameterNameIndex = exception.Message
				.IndexOf('"', startParameterNameIndex);

			if (startParameterNameIndex <= 0 || endParameterNameIndex <= startParameterNameIndex)
			{
				return CreateFallbackResult(exception, statusCode, isDevelopment, statusCodeExtension);
			}

			// The quoted text is "<type> <name>": the error is keyed by the name, as validation errors are by member,
			// and the type stays on the server.
			string quoted = exception
				.Message[startParameterNameIndex..endParameterNameIndex]
				.Trim();
			string parameterName = quoted[(quoted.LastIndexOf(' ') + 1)..];

			if (string.IsNullOrWhiteSpace(parameterName))
			{
				return CreateFallbackResult(exception, statusCode, isDevelopment, statusCodeExtension);
			}

			// Outside development the framework's message (types, binding sources) stays on the server.
			string errorMessage = isDevelopment
				? exception.Message
					.Replace("\\", string.Empty, StringComparison.InvariantCulture)
					.Replace("\"", string.Empty, StringComparison.InvariantCulture)
				: statusCodeExtension.GetDetail(statusCode);

			return Result
				.Failure()
				.WithTitle(statusCodeExtension.GetTitle(statusCode))
				.WithDetail(statusCodeExtension.GetDetail(statusCode))
				.WithStatusCode(statusCode)
				.WithException(exception)
				.WithError(parameterName, errorMessage);
		}
		catch (ArgumentOutOfRangeException)
		{
			return CreateFallbackResult(exception, statusCode, isDevelopment, statusCodeExtension);
		}

		static Result CreateFallbackResult(
			BadHttpRequestException exception,
			HttpStatusCode statusCode,
			bool isDevelopment,
			IHttpStatusCodeExtension statusCodeExtension)
		{
			// Development shows the underlying message. Outside development the generic status-code
			// detail is used, so an unparsed framework message is never surfaced to a client.
			string detail = isDevelopment && !string.IsNullOrWhiteSpace(exception.Message)
				? exception.Message
				: statusCodeExtension.GetDetail(statusCode);

			return Result
				.Failure()
				.WithTitle(statusCodeExtension.GetTitle(statusCode))
				.WithDetail(detail)
				.WithStatusCode(statusCode)
				.WithException(exception);
		}
	}

	/// <summary>
	/// Creates a ProblemDetails instance that represents the current operation result, using information from the
	/// specified HTTP context.
	/// </summary>
	/// <remarks>The title and detail are the result's, or the registered status texts (<see cref="IHttpStatusCodeExtension"/>);
	/// <c>instance</c> is the request path (no verb, no query string) and <c>type</c> is
	/// <c>https://httpstatuses.io/{status}</c>. The result's extensions become the problem's extensions. A 4xx failure
	/// carrying errors is validation problem details with its errors, keyed as the result keys them (the non-blank
	/// messages of each key, in order), and in development the exception under <c>exception</c> (so, in development, a
	/// 4xx carrying an exception without errors is validation problem details too); any other failure is plain problem
	/// details.
	/// The validation type is the framework's <see cref="HttpValidationProblemDetails"/>, not MVC's
	/// <see cref="ValidationProblemDetails"/> (which derives from it and serializes the same way): ASP.NET Core's
	/// source-generated problem details metadata covers the former only, so a trimmed or native AOT application cannot
	/// write the latter (see <see cref="ToProblemDetails{TValidationProblemDetails}"/>).</remarks>
	/// <param name="result">The result to describe.</param>
	/// <param name="context">The request the problem details answer.</param>
	/// <returns>The problem details: an <see cref="HttpValidationProblemDetails"/> for a 4xx failure carrying errors.</returns>
	public static ProblemDetails ToProblemDetails(this Result result, HttpContext context) =>
		Build(result, context, static () => new HttpValidationProblemDetails());

	/// <summary>
	/// Creates the problem details of <paramref name="result"/> as <see cref="ToProblemDetails(Result, HttpContext)"/>
	/// does, a 4xx failure carrying errors (in development, also a 4xx carrying an exception) being a
	/// <typeparamref name="TValidationProblemDetails"/> filled directly.
	/// </summary>
	/// <remarks>For MVC, whose XML formatters write <see cref="ValidationProblemDetails"/>: nothing is built twice.</remarks>
	/// <typeparam name="TValidationProblemDetails">The validation problem details to fill.</typeparam>
	/// <param name="result">The result to describe.</param>
	/// <param name="context">The request the problem details answer.</param>
	/// <returns>The problem details: a <typeparamref name="TValidationProblemDetails"/> for a 4xx failure carrying
	/// errors.</returns>
	public static ProblemDetails ToProblemDetails<TValidationProblemDetails>(this Result result, HttpContext context)
		where TValidationProblemDetails : HttpValidationProblemDetails, new() =>
		Build(result, context, static () => new TValidationProblemDetails());

	private static ProblemDetails Build(Result result, HttpContext context, Func<HttpValidationProblemDetails> validation)
	{
		ArgumentNullException.ThrowIfNull(result);
		ArgumentNullException.ThrowIfNull(context);

		HttpStatusCode statusCode = result.StatusCode;
		int status = (int)statusCode;

		ProblemDetails problemDetails = new();
		if (statusCode.IsValidationProblem)
		{
			// In development, the exception of a 4xx is listed with its errors.
			bool listsException = result.Exception is not null && HttpResultContext.IsDevelopment(context);

			if (result.HasErrors || listsException)
			{
				HttpValidationProblemDetails validationProblem = validation();
				AddErrors(validationProblem.Errors, result, listsException ? result.Exception : null);

				// Errors whose messages are all blank are none.
				if (validationProblem.Errors.Count > 0)
				{
					problemDetails = validationProblem;
				}
			}
		}

		IHttpStatusCodeExtension? statusTexts = result.Title is null || result.Detail is null
			? HttpResultContext.StatusCodeExtension(context)
			: null;
		problemDetails.Title = result.Title ?? statusTexts!.GetTitle(statusCode);
		problemDetails.Detail = result.Detail ?? statusTexts!.GetDetail(statusCode);
		problemDetails.Status = status;

		// RFC 9457 section 3.1: 'instance' is a URI reference identifying the occurrence. The HTTP
		// verb is not part of a URI, and the query string routinely carries tokens or other data that
		// should not be echoed into an error body.
		problemDetails.Instance = context.Request.Path;

		// RFC 9457 section 3.1.1: 'type' is a URI reference, not a CLR type name, which would also expose
		// internal implementation detail to clients.
		problemDetails.Type = TypeUri(status);

		if (result.HasExtensions)
		{
			foreach (ElementEntry entry in result.Extensions)
			{
				problemDetails.Extensions[entry.Key] = entry.Values.Count switch
				{
					0 => string.Empty,
					1 => entry.Values[0] ?? string.Empty,
					_ => string.Join(' ', entry.Values.ToArray()),
				};
			}
		}

		return problemDetails;
	}

	/// <summary>Adds the non-blank messages of each key of <paramref name="result"/> (a key repeated adds its messages),
	/// and <paramref name="exception"/> under <c>exception</c>.</summary>
	private static void AddErrors(IDictionary<string, string[]> errors, Result result, Exception? exception)
	{
		if (result.HasErrors)
		{
			foreach (ElementEntry entry in result.Errors)
			{
				int count = 0;
				foreach (string? value in entry.Values)
				{
					count += string.IsNullOrWhiteSpace(value) ? 0 : 1;
				}

				if (count == 0)
				{
					continue;
				}

				string[] messages = new string[count];
				int index = 0;
				foreach (string? value in entry.Values)
				{
					if (!string.IsNullOrWhiteSpace(value))
					{
						messages[index++] = value;
					}
				}

				errors[entry.Key] = errors.TryGetValue(entry.Key, out string[]? existing) ? [.. existing, .. messages] : messages;
			}
		}

		if (exception is not null)
		{
			errors["exception"] = [exception.ToString()];
		}
	}

	// The type URI of each status, formatted once.
	private static readonly string?[] s_typeUris = new string?[600];

	/// <summary>The problem type of <paramref name="status"/>: <c>https://httpstatuses.io/{status}</c>.</summary>
	internal static string TypeUri(int status) =>
		status is >= 0 and < 600
			? s_typeUris[status] ??= $"https://httpstatuses.io/{status}"
			: $"https://httpstatuses.io/{status}";
}
