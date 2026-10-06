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
using System.Security;
using System.Security.Authentication;
using System.Text;

namespace System;

/// <summary>
/// Provides extension methods for working with <see cref="Exception"/> instances, enabling enhanced exception message
/// retrieval and analysis.
/// </summary>
/// <remarks>Use the methods in this class to extract detailed information from exception objects, such as
/// aggregating messages from nested inner exceptions for improved logging and diagnostics. All methods are static and
/// designed to simplify common exception handling scenarios.</remarks>
public static class ExceptionExtensions
{
	/// <summary>
	/// Retrieves the full message chain from the exception and all inner exceptions as a single string.
	/// </summary>
	/// <param name="exception">The exception from which to extract the message chain.</param>
	/// <remarks>Use this method to obtain a comprehensive error message for logging or diagnostic
	/// purposes. The returned string includes the message from the initial exception followed by messages from each
	/// inner exception in order.</remarks>
	/// <returns>A string containing the messages from the exception and each inner exception, separated by line breaks.</returns>
	public static string GetFullExceptionMessage(this Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		StringBuilder message = new();
		_ = message.AppendLine(exception.Message);

		while (exception.InnerException is not null)
		{
			exception = exception.InnerException;
			_ = message.AppendLine(exception.Message);
		}

		return message.ToString();
	}

	/// <summary>
	/// Retrieves a collection of element entries extracted from the associated exception and its inner exceptions,
	/// including validation and JSON-based error details.
	/// </summary>
	/// <param name="exception">The exception from which to extract element entries.</param>
	/// <remarks>This method traverses the exception tree, including aggregate and inner exceptions,
	/// to collect validation errors and errors represented in JSON format. The returned collection may include
	/// entries from multiple sources within the exception hierarchy. </remarks>
	/// <returns>An <see cref="ElementCollection"/> containing all element entries found within the exception hierarchy.
	/// Returns an empty collection if no entries are found.</returns>
	public static ElementCollection GetElementEntries(this Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return ElementEntriesOrNull(exception) ?? [];
	}

	/// <summary>The entries of <see cref="GetElementEntries"/>, or <see langword="null"/> when there are none: nothing is
	/// created for an exception that carries none.</summary>
	internal static ElementCollection? ElementEntriesOrNull(Exception exception)
	{
		// The usual exception, alone: its message is the only place to look.
		if (exception.InnerException is null && exception is not (AggregateException or ValidationException))
		{
			return ResultExtensions.ErrorsOrNull(exception.Message);
		}

		var buffer = new List<ElementEntry>(capacity: 8);
		var stack = new Stack<Exception>();
		var visited = new HashSet<Exception>();

		if (exception is AggregateException agg)
		{
			foreach (Exception? ex in agg.Flatten().InnerExceptions)
			{
				stack.Push(ex);
			}
		}
		else
		{
			stack.Push(exception);
		}

		while (stack.Count > 0)
		{
			Exception current = stack.Pop();
			if (!visited.Add(current))
			{
				continue;
			}

			if (current is ValidationException validationException)
			{
				buffer.AddRange(validationException is MultipleValidationException multiple
					? multiple.ValidationResults.ToElementCollection()
					: validationException.ValidationResult.ToElementCollection());
			}
			else if (ResultExtensions.ErrorsOrNull(current.Message) is { } errors)
			{
				buffer.AddRange(errors);
			}

			if (current is AggregateException currentAgg)
			{
				foreach (Exception inner in currentAgg.Flatten().InnerExceptions)
				{
					stack.Push(inner);
				}
			}
			else if (current.InnerException is not null)
			{
				stack.Push(current.InnerException);
			}
		}

		return buffer.Count == 0 ? null : ElementCollection.With(buffer);
	}

	// Non-standard "client closed request" (nginx). HttpStatusCode has no member for it.
	private const HttpStatusCode ClientClosedRequest = (HttpStatusCode)499;

	/// <summary>
	/// Maps the provided exception to an appropriate HTTP status code.
	/// </summary>
	/// <remarks>The first matching rule wins: an <see cref="HttpRequestException"/> carrying a status code returns
	/// that code; <see cref="ArgumentException"/> (and subclasses), <see cref="ValidationException"/> and
	/// <see cref="FormatException"/> return 400; <see cref="AuthenticationException"/> returns 401;
	/// <see cref="UnauthorizedAccessException"/> and <see cref="SecurityException"/> return 403;
	/// <see cref="KeyNotFoundException"/>, <see cref="FileNotFoundException"/> and
	/// <see cref="DirectoryNotFoundException"/> return 404; <see cref="NotSupportedException"/> returns 405;
	/// <see cref="TimeoutException"/> returns 408; <see cref="InvalidDataException"/> returns 422;
	/// <see cref="NotImplementedException"/> returns 501; an <see cref="OperationCanceledException"/> caused by a
	/// <see cref="TimeoutException"/> returns 504 and any other <see cref="OperationCanceledException"/> returns the
	/// non-standard 499 (client closed request); anything else returns 500.</remarks>
	/// <param name="exception">The exception to map to an HTTP status code.</param>
	/// <returns>The corresponding HTTP status code.</returns>
	public static HttpStatusCode GetHttpStatusCode(this Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		return exception switch
		{
			HttpRequestException { StatusCode: { } statusCode } => statusCode,
			ArgumentException or ValidationException or FormatException => HttpStatusCode.BadRequest,
			AuthenticationException => HttpStatusCode.Unauthorized,
			UnauthorizedAccessException or SecurityException => HttpStatusCode.Forbidden,
			KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException => HttpStatusCode.NotFound,
			NotSupportedException => HttpStatusCode.MethodNotAllowed,
			TimeoutException => HttpStatusCode.RequestTimeout,
			InvalidDataException => HttpStatusCode.UnprocessableContent,
			NotImplementedException => HttpStatusCode.NotImplemented,
			OperationCanceledException { InnerException: TimeoutException } => HttpStatusCode.GatewayTimeout,
			OperationCanceledException => ClientClosedRequest,
			_ => HttpStatusCode.InternalServerError
		};
	}
}
