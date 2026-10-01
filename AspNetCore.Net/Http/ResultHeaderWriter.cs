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
using System.Results;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides functionality to write HTTP response headers for a result in an ASP.NET Core context.
/// </summary>
/// <remarks>This class sets the response content type, appends custom headers, and handles authentication-related
/// headers when the result indicates an unauthorized status. It is typically used to format the HTTP response
/// for GraphQL or similar APIs based on the result.</remarks>
public sealed class ResultHeaderWriter : IResultHeaderWriter
{
	/// <inheritdoc/>
	public async Task WriteAsync(HttpContext context, Result result)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(result);

		(HttpStatusCode StatusCode, ElementCollection Headers, Uri? Location) info = ExtractInfo(result);

		// Nothing can be written once the response has started; assigning StatusCode then throws
		// InvalidOperationException, turning a handled failure into an unhandled one. Reachable from
		// the MVC result pipeline, where a filter may run after the body has begun.
		if (context.Response.HasStarted)
		{
			return;
		}

		context.Response.StatusCode = (int)info.StatusCode;

		// Only for a success with a body, and only as the endpoint declares it for this status. A failure's
		// body is problem details, whose writer sets its own content type; a bodiless success has none. The
		// JSON default used to be applied to every response, and the content type chosen regardless of the
		// status sent successes as application/problem+json.
		if (result.IsSuccess && result.GetObjectValue() is { } value)
		{
			string? declared = context.GetContentType();

			// A string is written as is, never serialized: a declared JSON type would mislabel it, and the Request
			// Delegate Generator sets no content type for it.
			context.Response.ContentType ??= value is string && (declared is null || IsJson(declared))
				? "text/plain; charset=utf-8"
				: declared;
		}

		if (info.Location is not null)
		{
			context.Response.Headers.Location =
				new StringValues(info.Location.ToString());
		}

		foreach (ElementEntry header in info.Headers)
		{
			// Result.Headers is application-supplied and may carry values derived from user input.
			// A name or value containing CR/LF would split the response (header injection), so
			// anything malformed is dropped rather than written.
			if (!IsValidHeaderName(header.Key) || !header.Values.All(IsValidHeaderValue))
			{
				continue;
			}

			context.Response.Headers.Append(
				header.Key,
				new StringValues([.. header.Values]));
		}

		if (info.StatusCode == HttpStatusCode.Unauthorized)
		{
			if (context.RequestServices.GetService<IAuthenticationSchemeProvider>()
				is { } schemeProvider)
			{
				IEnumerable<AuthenticationScheme> requestSchemes =
					await schemeProvider
						.GetRequestHandlerSchemesAsync()
						.ConfigureAwait(false);

				AuthenticationScheme? defaultScheme =
					await schemeProvider
						.GetDefaultAuthenticateSchemeAsync()
						.ConfigureAwait(false);

				IEnumerable<AuthenticationScheme> allSchemes =
					await schemeProvider
						.GetAllSchemesAsync()
						.ConfigureAwait(false);

				AuthenticationScheme? scheme =
					 requestSchemes.FirstOrDefault()
						 ?? defaultScheme
						 ?? allSchemes.FirstOrDefault();

				if (scheme is not null)
				{
					// A bare scheme name is not a valid challenge. RFC 9110 section 11.6.1 requires
					// at least the scheme followed by its parameters, so a client receiving just
					// "Bearer" had nothing to act on.
					context.Response.Headers.Append(
						HeaderNames.WWWAuthenticate,
						$"{scheme.Name} realm=\"{context.Request.Host.Host}\"");
				}
			}
		}
	}

	private static bool IsJson(string contentType) =>
		MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? mediaType)
		&& (mediaType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
			|| mediaType.Suffix.Equals("json", StringComparison.OrdinalIgnoreCase));

	private static bool IsValidHeaderName(string? name) =>
		!string.IsNullOrEmpty(name)
		&& name.All(static c => c > 32 && c < 127 && c != ':');

	private static bool IsValidHeaderValue(string? value) =>
		value is null || value.All(static c => c is not ('\r' or '\n' or '\0'));

	private static (HttpStatusCode StatusCode, ElementCollection Headers, Uri? Location) ExtractInfo(Result result)
	{
		return result.IsSuccess switch
		{
			true => (result.StatusCode, result.Headers, result.Location),
			false => (result.StatusCode, result.Headers, default),
		};
	}
}
