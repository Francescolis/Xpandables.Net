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
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the request content for a REST API call based on the provided context. It serializes string content and adds
/// it to the request message.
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
		Justification = "Ownership of the StringContent transfers to the HttpRequestMessage or to the MultipartFormDataContent; disposing it here would empty the body before it is sent.")]
	public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		cancellationToken.ThrowIfCancellationRequested();

		if (!CanCompose(context))
		{
			throw new InvalidOperationException("The current composer cannot compose the given request context.");
		}

		object contentObject = ((IRestString)context.Request).GetStringContent();
		Type contentType = contentObject.GetType();

		// Both shapes — body object identical to the request, and body object distinct from it — go
		// through the same resolved metadata. The second used to fall back to
		// JsonSerializer.Serialize(object, JsonSerializerOptions), a reflection-based overload whose
		// IL2026/IL3050 requirements were suppressed unconditionally with Justification = "<Pending>".
		// That is what made the package's IsAotCompatible claim false: a published app hit the fallback
		// and failed at run time with no metadata for the body type.
		JsonTypeInfo jsonTypeInfo = ResolveBodyTypeInfo(contentType);

		string serializedContent = JsonSerializer.Serialize(contentObject, jsonTypeInfo);

		StringContent content = new(
			serializedContent,
			Encoding.UTF8,
			context.Attribute.ContentType);

		if (context.Message.Content is MultipartFormDataContent multipart)
		{
			multipart.Add(content);
		}
		else
		{
			context.Message.Content = content;
		}
		return ValueTask.CompletedTask;
	}

	/// <summary>
	/// Resolves the serialization metadata for a request body type, translating a missing registration into
	/// an actionable message.
	/// </summary>
	/// <remarks>
	/// An anonymous type is the usual cause. Anonymous types cannot be source-generated, so they can never be
	/// serialized in a trimmed or AOT application — previously they silently took the reflection fallback and
	/// only failed once published.
	/// </remarks>
	private JsonTypeInfo ResolveBodyTypeInfo(Type contentType)
	{
		try
		{
			return jsonSerializerContext.ResolveJsonTypeInfo(contentType);
		}
		catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
		{
			throw new RestConfigurationException(
				$"No JSON metadata is registered for the request body type '{contentType}'. " +
				"Add it to a source-generated JsonSerializerContext with [JsonSerializable(typeof(...))] and " +
				"register that context. If the body is an anonymous type, replace it with a named type — " +
				"anonymous types cannot be source-generated and are not supported when trimming or publishing " +
				"ahead of time.",
				exception);
		}
	}
}
