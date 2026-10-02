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
using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the JSON body of an <see cref="IRestString"/> request: the object <see cref="IRestString.GetStringContent"/>
/// returns, serialized as UTF-8 JSON with the metadata of its runtime type, with the attribute's content type
/// (<c>charset=utf-8</c> added when absent).
/// </summary>
public sealed class RestStringComposer(IJsonSerializerContext jsonSerializerContext) : IRestRequestComposer
{
	/// <inheritdoc/>
	public int Order => 100;

	/// <inheritdoc/>
	public bool CanCompose(RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return context.Request is IRestString
			&& (context.Attribute.Location & Location.Body) == Location.Body
			&& context.Attribute.BodyFormat == BodyFormat.String;
	}
	/// <inheritdoc/>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "Ownership of the content passes to the HttpRequestMessage or to the MultipartFormDataContent, which disposes it with the message.")]
	public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		cancellationToken.ThrowIfCancellationRequested();

		RestComposition.EnsureCanCompose(this, context);

		object contentObject = ((IRestString)context.Request).GetStringContent();

		// Resolved metadata only: the reflection-based overload is not AOT-safe. UTF-8 bytes straight from the
		// serializer: no UTF-16 string encoded again, and a Content-Length a retry can resend.
		byte[] json = JsonSerializer.SerializeToUtf8Bytes(contentObject, ResolveBodyTypeInfo(contentObject.GetType()));

		ByteArrayContent content = new(json);
		MediaTypeHeaderValue mediaType = RestComposition.MediaType(context.Attribute.ContentType);
		mediaType.CharSet ??= "utf-8";
		content.Headers.ContentType = mediaType;

		RestComposition.SetBody(context, content);
		return ValueTask.CompletedTask;
	}

	/// <summary>
	/// Resolves the serialization metadata for a request body type, translating a missing registration into
	/// an actionable message.
	/// </summary>
	/// <remarks>
	/// An anonymous type is the usual cause. Anonymous types cannot be source-generated, so they can never be
	/// serialized in a trimmed or AOT application; there is no reflection fallback, so the error is raised on the
	/// first send rather than only once published.
	/// </remarks>
	private JsonTypeInfo ResolveBodyTypeInfo(Type contentType) =>
		RestJsonMetadata.Resolve(
			jsonSerializerContext,
			contentType,
			"request body type",
			"If the body is an anonymous type, replace it with a named type — anonymous types cannot be source-generated " +
			"and are not supported when trimming or publishing ahead of time.");
}
