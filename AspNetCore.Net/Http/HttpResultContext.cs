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
using System.Events.DomainEvents;
using System.Net;
using System.Reflection;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// What the result middleware, the problem details service and the result extensions read from the request: the host
/// environment, the status texts, and the failure an exception becomes.
/// </summary>
/// <remarks>The middleware and the problem details service share this one mapping, so both unwrap a
/// <see cref="TargetInvocationException"/> and report the binding errors of a <see cref="BadHttpRequestException"/>
/// alike.</remarks>
internal static class HttpResultContext
{
	private static readonly HttpStatusCodeExtension s_statusCodeExtension = new();

	/// <summary>Whether the host runs in development, as its <see cref="IWebHostEnvironment"/> says; a host without one
	/// is not.</summary>
	internal static bool IsDevelopment(HttpContext context) =>
		context.RequestServices.GetService<IWebHostEnvironment>()?.IsDevelopment() ?? false;

	/// <summary>The registered status texts, or the default ones (shared: the default is stateless).</summary>
	internal static IHttpStatusCodeExtension StatusCodeExtension(HttpContext context) =>
		context.RequestServices.GetService<IHttpStatusCodeExtension>() ?? s_statusCodeExtension;

	/// <summary>The non-standard 499 (client closed request) <see cref="ExceptionExtensions.GetHttpStatusCode"/> gives a
	/// cancellation.</summary>
	internal const HttpStatusCode ClientClosedRequest = (HttpStatusCode)499;

	/// <summary>A 499 the request did not cause, as the server failure (500) it is: the registered 500 texts, and the
	/// result's errors, headers, extensions and exception.</summary>
	/// <remarks>Shared with the MVC result filter (Xpandables.AspNetCore.Mvc).</remarks>
	internal static Result AsServerFailure(Result result, HttpContext context)
	{
		IHttpStatusCodeExtension statusTexts = StatusCodeExtension(context);
		Result failure = Result.Failure(HttpStatusCode.InternalServerError)
			.WithTitle(statusTexts.GetTitle(HttpStatusCode.InternalServerError))
			.WithDetail(statusTexts.GetDetail(HttpStatusCode.InternalServerError));

		// Read through the flags: a collection the source does not hold is created on neither result.
		if (result.HasErrors)
		{
			failure = failure.WithErrors(result.Errors);
		}

		if (result.HasHeaders)
		{
			failure = failure.WithHeaders(result.Headers);
		}

		if (result.HasExtensions)
		{
			failure = failure.WithExtensions(result.Extensions);
		}

		return result.Exception is { } exception ? failure.WithException(exception) : failure;
	}

	/// <summary>The failure <paramref name="exception"/> becomes, with the registered status texts; its message (as
	/// title) only in development.</summary>
	/// <remarks>The registered <see cref="IExceptionStatusMapper"/> is consulted first, for every exception. A 499 the
	/// request did not cause, whoever chose it (a <see cref="ResultException"/>, the mapper), is the server failure
	/// (<see cref="AsServerFailure"/>): to an aborted request it is kept.</remarks>
	internal static Result ToResult(Exception exception, HttpContext context)
	{
		Result result = FromThrown(exception, context);
		return result.StatusCode == ClientClosedRequest && !context.RequestAborted.IsCancellationRequested
			? AsServerFailure(result, context)
			: result;
	}

	private static Result FromThrown(Exception exception, HttpContext context)
	{
		if (exception is TargetInvocationException { InnerException: { } inner })
		{
			exception = inner;
		}

		if (context.RequestServices.GetService<IExceptionStatusMapper>() is { } mapper
			&& mapper.TryGetStatusCode(exception, out HttpStatusCode mapped))
		{
			return FromException(exception, mapped, context);
		}

		return exception switch
		{
			BadHttpRequestException badHttpRequest => badHttpRequest.ToResult(context),
			ResultException resultException => resultException.Result,
			_ => FromException(exception, StatusCodeOf(exception, context), context)
		};
	}

	/// <summary>The status of an exception the application does not map: 409 for a lost append race
	/// (<see cref="EventStreamConcurrencyException"/>), else <see cref="ExceptionExtensions.GetHttpStatusCode"/>, whose
	/// 499 is a server failure (500) unless the request was aborted: an application token cancelled the work.</summary>
	private static HttpStatusCode StatusCodeOf(Exception exception, HttpContext context)
	{
		HttpStatusCode statusCode = exception is EventStreamConcurrencyException
			? HttpStatusCode.Conflict
			: exception.GetHttpStatusCode();

		return statusCode == ClientClosedRequest && !context.RequestAborted.IsCancellationRequested
			? HttpStatusCode.InternalServerError
			: statusCode;
	}

	/// <summary>The policy of the validation error keys: the <see cref="JsonSerializerOptions.PropertyNamingPolicy"/> of the
	/// registered <see cref="Microsoft.AspNetCore.Http.Json.JsonOptions"/> (camelCase, the web default), the names as
	/// declared when the application set it to <see langword="null"/>; <see langword="null"/> (camelCase) without
	/// options.</summary>
	internal static JsonNamingPolicy? NamingPolicy(HttpContext context) =>
		context.RequestServices.GetService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>() is { } options
			? options.Value.SerializerOptions.PropertyNamingPolicy ?? DeclaredNamePolicy.Instance
			: null;

	/// <summary>The names as declared: the JSON options' <see langword="null"/> policy.</summary>
	private sealed class DeclaredNamePolicy : JsonNamingPolicy
	{
		internal static readonly DeclaredNamePolicy Instance = new();

		public override string ConvertName(string name) => name;
	}

	private static Result FromException(Exception exception, HttpStatusCode statusCode, HttpContext context)
	{
		IHttpStatusCodeExtension statusTexts = StatusCodeExtension(context);
		string title = IsDevelopment(context) ? exception.Message : statusTexts.GetTitle(statusCode);

		// A ResultException and a ValidationException are converted by what they carry and ignore the status passed:
		// the converted copy (never the exception's own result) keeps its errors, extensions and headers, with the
		// status the application chose.
		if (exception is ResultException or ValidationException)
		{
			Result converted = exception is ValidationException validation
				? validation.ToResult(NamingPolicy(context))
				: exception.ToResult();
			return converted
				.WithStatusCode(statusCode)
				.WithTitle(title)
				.WithDetail(statusTexts.GetDetail(statusCode))
				.WithException(exception);
		}

		return exception
			.ToResult(statusCode, title, NamingPolicy(context))
			.WithDetail(statusTexts.GetDetail(statusCode));
	}
}
