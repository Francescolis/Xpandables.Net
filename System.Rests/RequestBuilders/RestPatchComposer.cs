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
using System.Globalization;
using System.Text.Json;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the JSON Patch (RFC 6902) body of a PATCH request from <see cref="IRestPatch.PatchOperations"/>.
/// </summary>
/// <remarks>The operations are written with <see cref="Utf8JsonWriter"/>: <c>op</c>, <c>from</c> and <c>path</c> as
/// strings (<c>from</c> only when set), <c>value</c> (only when not null) as JSON - primitives (<see cref="byte"/>,
/// <see cref="sbyte"/>, <see cref="short"/>, <see cref="ushort"/>, <see cref="int"/>, <see cref="uint"/>,
/// <see cref="long"/>, <see cref="ulong"/>, <see cref="float"/>, <see cref="double"/>, <see cref="decimal"/>,
/// <see cref="bool"/>, <see cref="string"/>, <see cref="char"/>, <see cref="Guid"/>, <see cref="DateTime"/>,
/// <see cref="DateTimeOffset"/>, <see cref="DateOnly"/>, <see cref="TimeOnly"/>) directly, any other type through the metadata the application registers
/// (<see cref="IJsonSerializerContext"/>), as for bodies; a value whose type has no metadata throws
/// <see cref="RestConfigurationException"/>. <see cref="IPatchOperation"/> exposes no serializable members; <c>GetOperation()</c> reaches the
/// <see cref="PatchOperation"/> that carries them.</remarks>
/// <param name="jsonSerializerContext">The metadata for operation values that are not primitives.</param>
public sealed class RestPatchComposer(IJsonSerializerContext jsonSerializerContext) : IRestRequestComposer
{
	/// <inheritdoc/>
	public int Order => 100;

	/// <inheritdoc/>
	public bool CanCompose(RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return context.Request is IRestPatch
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

		using var body = new MemoryStream();
		using (var writer = new Utf8JsonWriter(body))
		{
			writer.WriteStartArray();
			foreach (IPatchOperation item in ((IRestPatch)context.Request).PatchOperations)
			{
				PatchOperation operation = item.GetOperation();
				writer.WriteStartObject();
				writer.WriteString("op"u8, operation.Op);
				if (operation.From is not null)
				{
					writer.WriteString("from"u8, operation.From);
				}

				writer.WriteString("path"u8, operation.Path);
				if (operation.Value is { } value)
				{
					writer.WritePropertyName("value"u8);
					WriteValue(writer, value);
				}

				writer.WriteEndObject();
			}

			writer.WriteEndArray();
		}

		ByteArrayContent content = new(body.ToArray());
		content.Headers.ContentType = RestComposition.MediaType(context.Attribute.ContentType);

		RestComposition.SetBody(context, content);
		return ValueTask.CompletedTask;
	}

	private void WriteValue(Utf8JsonWriter writer, object value)
	{
		switch (value)
		{
			case string text: writer.WriteStringValue(text); break;
			case bool flag: writer.WriteBooleanValue(flag); break;
			case int number: writer.WriteNumberValue(number); break;
			case long number: writer.WriteNumberValue(number); break;
			case double number: writer.WriteNumberValue(number); break;
			case float number: writer.WriteNumberValue(number); break;
			case decimal number: writer.WriteNumberValue(number); break;
			case short number: writer.WriteNumberValue(number); break;
			case ushort number: writer.WriteNumberValue(number); break;
			case byte number: writer.WriteNumberValue(number); break;
			case sbyte number: writer.WriteNumberValue(number); break;
			case uint number: writer.WriteNumberValue(number); break;
			case ulong number: writer.WriteNumberValue(number); break;
			case char character: writer.WriteStringValue(character.ToString()); break;
			case Guid guid: writer.WriteStringValue(guid); break;
			case DateTime date: writer.WriteStringValue(date); break;
			case DateTimeOffset date: writer.WriteStringValue(date); break;
			case DateOnly date: writer.WriteStringValue(date.ToString("O", CultureInfo.InvariantCulture)); break;
			case TimeOnly time: writer.WriteStringValue(time.ToString("O", CultureInfo.InvariantCulture)); break;
			default:
				// Enums and every other type go through the application's metadata, which carries its naming policy.
				JsonSerializer.Serialize(writer, value,
					RestJsonMetadata.Resolve(jsonSerializerContext, value.GetType(), "patch operation value"));
				break;
		}
	}
}
