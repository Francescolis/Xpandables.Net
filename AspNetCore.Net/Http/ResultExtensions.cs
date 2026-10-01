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

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides extension methods for the <see cref="Result"/> type to facilitate integration with ASP.NET Core model validation
/// and related workflows.
/// </summary>
public static class ResultExtensions
{
	/// <summary>
	/// Converts a BadHttpRequestException to a <see cref="Result"/> representing a standardized HTTP bad request error
	/// response.
	/// </summary>
	/// <remarks>In development environments, the error detail will include the full exception message. In
	/// other environments, a generic error detail is provided. The resulting result includes the parameter
	/// name and error message extracted from the exception, if available.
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

		IHttpStatusCodeExtension statusCodeExtension = context.RequestServices
			.GetService<IHttpStatusCodeExtension>() ?? new HttpStatusCodeExtension();

		// Resolved from the host, not by probing environment variables. The previous expression
		// defaulted to "Development" when neither DOTNET_ENVIRONMENT nor ASPNETCORE_ENVIRONMENT was
		// set — the unsafe default, and the common case in a container — so a production deployment
		// could leak exception detail. IWebHostEnvironment is already used this way elsewhere in
		// this file.
		bool isDevelopment = context.RequestServices
			.GetService<IWebHostEnvironment>()?
			.IsDevelopment() ?? false;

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

			string parameterName = exception
				.Message[startParameterNameIndex..endParameterNameIndex]
				.Trim();

			if (string.IsNullOrWhiteSpace(parameterName))
			{
				return CreateFallbackResult(exception, statusCode, isDevelopment, statusCodeExtension);
			}

			string errorMessage = exception.Message
				.Replace("\\", string.Empty, StringComparison.InvariantCulture)
				.Replace("\"", string.Empty, StringComparison.InvariantCulture);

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
			// The isDevelopment argument was accepted and then ignored, so the documented
			// "development shows the underlying message" behaviour did not exist in either
			// environment. Outside development the generic status-code detail is used, so an
			// unparsed framework message is never surfaced to a client.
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
	/// The errors of <paramref name="result"/> as the problem details <c>errors</c> member: the non-blank messages of
	/// each key, in order, and in development the exception under <c>exception</c>.
	/// </summary>
	private static Dictionary<string, string[]> ToValidationErrors(this Result result, bool isDevelopment)
	{
		Dictionary<string, string[]> errors = new(StringComparer.Ordinal);

		foreach (ElementEntry entry in result.Errors)
		{
			string[] messages = [.. entry.Values.Where(static value => !string.IsNullOrWhiteSpace(value))!];
			if (messages.Length > 0)
			{
				errors[entry.Key] = errors.TryGetValue(entry.Key, out string[]? existing) ? [.. existing, .. messages] : messages;
			}
		}

		if (isDevelopment && result.Exception is not null)
		{
			errors["exception"] = [result.Exception.ToString()];
		}

		return errors;
	}

	/// <summary>
	/// Creates a ProblemDetails instance that represents the current operation result, using information from the
	/// specified HTTP context.
	/// </summary>
	/// <remarks>In development environments, the returned ProblemDetails includes the type name for
	/// additional context. The instance property is set to the HTTP method and request path. Additional data from
	/// the operation result is included in the Extensions property.</remarks>
	/// <param name="result"></param>
	/// <param name="context">The current HTTP context from which request information is obtained. Cannot be null.</param>
	/// <returns>A ProblemDetails object containing details about the operation result, including status, title, detail, and
	/// request instance information. Returns an <see cref="HttpValidationProblemDetails"/> carrying the errors if the
	/// status code indicates a validation problem.</returns>
	/// <remarks>The validation type is the framework's <see cref="HttpValidationProblemDetails"/>, not MVC's
	/// <see cref="ValidationProblemDetails"/> (which derives from it and serializes the same way): ASP.NET Core's
	/// source-generated problem details metadata covers the former only, so a trimmed or native AOT application could
	/// not write the latter.</remarks>
	public static ProblemDetails ToProblemDetails(this Result result, HttpContext context)
	{
		ArgumentNullException.ThrowIfNull(result);
		ArgumentNullException.ThrowIfNull(context);

		IHttpStatusCodeExtension statusCodeExtension = context.RequestServices
			.GetService<IHttpStatusCodeExtension>() ?? new HttpStatusCodeExtension();

		bool isDevelopment = context.RequestServices
			.GetRequiredService<IWebHostEnvironment>()
			.IsDevelopment();

		string title = result.Title ?? statusCodeExtension.GetTitle(result.StatusCode);
		string detail = result.Detail ?? statusCodeExtension.GetDetail(result.StatusCode);
		int status = (int)result.StatusCode;

		// RFC 9457 section 3.1: 'instance' is a URI reference identifying the occurrence. The HTTP
		// verb is not part of a URI, and the query string routinely carries tokens or other data that
		// should not be echoed into an error body.
		string instance = context.Request.Path;

		// RFC 9457 section 3.1.1: 'type' is a URI reference, not a CLR type name. Emitting the
		// exception's type name also leaked internal implementation detail to clients on this path,
		// which — unlike the equivalent in ResultProblemDetailsService — had no development-only guard.
		string type = $"https://httpstatuses.io/{status}";

		IDictionary<string, object?> extensions = result.Extensions.ToDictionaryObject();

		ProblemDetails problemDetails = result.StatusCode.IsValidationProblem
			? new HttpValidationProblemDetails(result.ToValidationErrors(isDevelopment))
			{
				Title = title,
				Detail = detail,
				Status = status,
				Instance = instance,
				Type = type,
				Extensions = extensions
			}
			: new ProblemDetails()
			{
				Title = title,
				Detail = detail,
				Status = status,
				Instance = instance,
				Type = type,
				Extensions = extensions
			};

		return problemDetails;
	}
}
