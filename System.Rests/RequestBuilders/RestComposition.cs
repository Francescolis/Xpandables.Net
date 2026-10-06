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
using System.Collections.Concurrent;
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
			throw new InvalidOperationException(
				$"{composer.GetType().Name} cannot compose the request {context.Request.GetType().Name}.");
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

	/// <summary>Sets the attribute's content type on <paramref name="content"/>, as the text its parsed value gives (with
	/// <c>charset=utf-8</c> when <paramref name="addCharSet"/> and none is given); parsed again only if read.</summary>
	/// <exception cref="RestConfigurationException">The content type is not a media type.</exception>
	internal static void SetContentType(RestRequestContext context, HttpContent content, bool addCharSet)
	{
		string value = ContentTypeText(context.Attribute.ContentType, addCharSet);
		_ = content.Headers.Remove(RestRequestPlan.ContentTypeHeader);
		_ = content.Headers.TryAddWithoutValidation(RestRequestPlan.ContentTypeHeader, value);
	}

	/// <summary>A content type, parameters included (<c>application/json; charset=utf-8</c>), as its parsed value writes
	/// it.</summary>
	/// <exception cref="RestConfigurationException"><paramref name="value"/> is not a media type.</exception>
	internal static string ContentTypeText(string value, bool addCharSet)
	{
		ConcurrentDictionary<string, string> texts = addCharSet ? s_contentTypesWithCharSet : s_contentTypes;
		if (texts.TryGetValue(value, out string? text))
		{
			return text;
		}

		if (!MediaTypeHeaderValue.TryParse(value, out MediaTypeHeaderValue? parsed))
		{
			throw new RestConfigurationException($"The content type '{value}' is not a valid media type.");
		}

		if (addCharSet)
		{
			parsed.CharSet ??= "utf-8";
		}

		text = parsed.ToString();
		if (texts.Count < MaxKeptContentTypes)
		{
			_ = texts.TryAdd(value, text);
		}

		return text;
	}

	// The content types attributes carry, as sent: few and repeated. An invalid one is never kept, so every send throws.
	// ponytail: capped at 256 values, beyond which a value is parsed per send; a keyed LRU if an application has more.
	private const int MaxKeptContentTypes = 256;
	private static readonly ConcurrentDictionary<string, string> s_contentTypes = new(StringComparer.Ordinal);
	private static readonly ConcurrentDictionary<string, string> s_contentTypesWithCharSet = new(StringComparer.Ordinal);
}
