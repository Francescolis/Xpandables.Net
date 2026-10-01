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
using System.Net.Http.Headers;

namespace System.Rests.RequestBuilders;

/// <summary>What every request composer does the same way.</summary>
internal static class RestComposition
{
	/// <summary>Throws when <paramref name="composer"/> cannot compose <paramref name="context"/>.</summary>
	internal static void EnsureCanCompose(IRestRequestComposer composer, RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		if (!composer.CanCompose(context))
		{
			throw new InvalidOperationException("The current composer cannot compose the given request context.");
		}
	}

	/// <summary>Sets <paramref name="content"/> as the body, or adds it as a part when an earlier composer set a
	/// multipart body. Ownership passes to the message (or the multipart content), which disposes it.</summary>
	internal static void SetBody(RestRequestContext context, HttpContent content)
	{
		if (context.Message.Content is MultipartFormDataContent multipart)
		{
			multipart.Add(content);
		}
		else
		{
			context.Message.Content = content;
		}
	}

	/// <summary>The running request path: the factory seeds it from the attribute, earlier composers rewrite it.</summary>
	internal static string RunningPath(RestRequestContext context) =>
		context.Message.RequestUri?.OriginalString ?? context.Attribute.Path ?? "/";

	/// <summary>Parses a content type, parameters included (<c>application/json; charset=utf-8</c>).</summary>
	/// <exception cref="RestConfigurationException"><paramref name="value"/> is not a media type.</exception>
	internal static MediaTypeHeaderValue MediaType(string value) =>
		MediaTypeHeaderValue.TryParse(value, out MediaTypeHeaderValue? parsed)
			? parsed
			: throw new RestConfigurationException($"The content type '{value}' is not a valid media type.");
}
