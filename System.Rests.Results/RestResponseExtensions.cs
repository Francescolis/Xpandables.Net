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
		return CreateResult(response);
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
		return CreateResult(response);
	}

	private static Result<T> CreateResult<T>(RestResponse<T> response)
	{
		var result = Result
			.Success<T>(response.Result)
			.WithStatusCode(response.StatusCode)
			.WithTitle(response.ReasonPhrase ?? response.StatusCode.Title)
			.WithDetail(response.StatusCode.Detail)
			.WithHeaders(response.Headers)
			.ToResult<T>();

		if (response.Version is not null)
		{
			result.WithExtension("Version", response.Version.ToString());
		}

		if (response.Result is not null)
		{
			result.WithValue(response.Result);
		}

		if (response.Exception is not null)
		{
			ElementCollection errors = response.Exception.GetElementEntries();
			ElementCollection messageErrors = response.Exception.Message.ToErrors();

			if (!messageErrors.IsEmpty)
			{
				errors.AddRange(messageErrors);
			}

			result.WithException(response.Exception);

			if (!errors.IsEmpty)
			{
				foreach (ElementEntry error in errors)
				{
					if (result.Errors.TryGetValue(error.Key, out _))
					{
						continue;
					}

					result.WithError(error);

				}
			}
		}

		return result;
	}


	private static Result CreateResult(RestResponse response)
	{
		Result result = Result
			.Success()
			.WithStatusCode(response.StatusCode)
			.WithTitle(response.ReasonPhrase ?? response.StatusCode.Title)
			.WithDetail(response.StatusCode.Detail)
			.WithHeaders(response.Headers);

		if (response.Version is not null)
		{
			result.WithExtension("Version", response.Version.ToString());
		}

		if (response.Result is not null)
		{
			result.WithValue(response.Result);
		}

		if (response.Exception is not null)
		{
			ElementCollection errors = response.Exception.GetElementEntries();
			ElementCollection messageErrors = response.Exception.Message.ToErrors();

			if (!messageErrors.IsEmpty)
			{
				errors.AddRange(messageErrors);
			}

			result.WithException(response.Exception);

			if (!errors.IsEmpty)
			{
				foreach (ElementEntry error in errors)
				{
					if (result.Errors.TryGetValue(error.Key, out _))
					{
						continue;
					}

					result.WithError(error);

				}
			}
		}

		return result;
	}
}
