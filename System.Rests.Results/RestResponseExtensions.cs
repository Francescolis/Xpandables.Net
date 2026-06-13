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
using System.Net;
using System.Rests.Abstractions;
using System.Results;

namespace System.Rests;

/// <summary>
/// Provides helpers to convert REST responses into result primitives.
/// </summary>
public static class RestResponseExtensions
{
	/// <summary>
	/// Converts a non-generic <see cref="RestResponse"/> to a <see cref="Result"/>.
	/// </summary>
	/// <param name="response">The response to convert.</param>
	/// <returns>A success or failure result based on the response status code.</returns>
	public static Result ToResult(this RestResponse response)
	{
		ArgumentNullException.ThrowIfNull(response);
		return response.StatusCode.IsSuccess
			? CreateSuccessResult(response.StatusCode, response.Headers)
			: CreateFailureResult(response.ReasonPhrase, response.StatusCode, response.Headers, response.Exception);
	}

	/// <summary>
	/// Converts a generic <see cref="RestResponse{TResult}"/> to a <see cref="Result{T}"/>.
	/// </summary>
	/// <typeparam name="T">The resulting value type.</typeparam>
	/// <param name="response">The response to convert.</param>
	/// <returns>A success or failure result based on the response status code.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "<Pending>")]
	public static Result<T> ToResult<T>(this RestResponse<T> response)
	{
		ArgumentNullException.ThrowIfNull(response);
		return response.StatusCode.IsSuccess
			? CreateSuccessResult(response.StatusCode, response.Headers).ToResult<T>(response.Result!)
			: CreateFailureResult(response.ReasonPhrase, response.StatusCode, response.Headers, response.Exception).ToResult<T>();
	}

	private static Result CreateSuccessResult(HttpStatusCode statusCode, ElementCollection headers)
	{
		Result success = Result
			.Success()
			.WithStatusCode(statusCode)
			.WithTitle(statusCode.Title)
			.WithDetail(statusCode.Detail)
			.WithHeaders(headers);

		return success;
	}

	private static Result CreateFailureResult(
		string? reasonPhrase,
		HttpStatusCode statusCode,
		ElementCollection headers,
		Exception? exception)
	{
		Result failure = Result
			.Failure(statusCode)
			.WithTitle(reasonPhrase ?? statusCode.Title)
			.WithDetail(statusCode.Detail)
			.WithHeaders(headers);

		if (exception is null)
		{
			return failure;
		}

		ElementCollection errors = exception.GetElementEntries();
		ElementCollection messageErrors = exception.Message.ToErrors();
		if (!messageErrors.IsEmpty)
		{
			errors.AddRange(messageErrors);
		}

		failure.WithException(exception);

		if (!errors.IsEmpty)
		{
			foreach (ElementEntry error in errors)
			{
				if (failure.Errors.TryGetValue(error.Key, out _))
				{
					continue;
				}

				failure.WithError(error);

			}
		}

		return failure;
	}
}
