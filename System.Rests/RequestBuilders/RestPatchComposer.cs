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
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using static System.Rests.RestSettings;

namespace System.Rests.RequestBuilders;

/// <summary>
/// Composes the HTTP request body for a PATCH operation based on the provided context. It serializes patch operations
/// into a StringContent.
/// </summary>
public sealed class RestPatchComposer : IRestRequestComposer
{
	/// <inheritdoc/>
	public int Order => 100;

	/// <summary>
	/// Metadata for the patch document, taken straight from this library's own source-generated context.
	/// </summary>
	/// <remarks>
	/// <para>Composing a PATCH used to append <c>PatchOperationJsonContext.Default</c> to the caller's
	/// <see cref="JsonSerializerOptions.TypeInfoResolverChain"/> on first use, guarded by a static flag. That was
	/// wrong in four separate ways, and only the first is about AOT:</para>
	/// <list type="bullet">
	/// <item><description>mutating <see cref="JsonSerializerOptions"/> throws once the instance is frozen, which
	/// happens the first time anything serializes with it — so a PATCH issued after any other request failed;</description></item>
	/// <item><description>the flag was <see langword="static"/>, so a second container never received the resolver
	/// and its PATCH requests failed to resolve the operation type;</description></item>
	/// <item><description>the flag was read outside the lock without being volatile;</description></item>
	/// <item><description>it mutated state the caller owns, as a side effect of sending a request.</description></item>
	/// </list>
	/// <para>None of it was necessary: the collection type is already declared on the context, so the metadata can
	/// be read directly and the caller's options left untouched.</para>
	/// </remarks>
	/// <remarks>
	/// <para>The metadata is for <c>Collection&lt;PatchOperation&gt;</c>, not <c>Collection&lt;IPatchOperation&gt;</c>.
	/// <see cref="IPatchOperation"/> declares no serializable members — only an internal <c>GetOperation()</c> — so
	/// serializing the collection through the interface emitted <c>[{},{}]</c>: every PATCH request went out with
	/// its operations erased. The concrete <see cref="PatchOperation"/> carries the <c>op</c>, <c>path</c>,
	/// <c>from</c> and <c>value</c> members that RFC 6902 requires, and <c>GetOperation()</c> exists precisely to
	/// reach it.</para>
	/// </remarks>
	private static readonly JsonTypeInfo<Collection<PatchOperation>> s_patchOperationsTypeInfo =
		(JsonTypeInfo<Collection<PatchOperation>>)(PatchOperationJsonContext.Default
			.GetTypeInfo(typeof(Collection<PatchOperation>))
			?? throw new InvalidOperationException(
				$"'{nameof(PatchOperationJsonContext)}' does not declare '{typeof(Collection<PatchOperation>)}'."));

	/// <inheritdoc/>
	public bool CanCompose(RestRequestContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return context.Request is IRestPatch
			&& (context.Attribute.Location & Location.Body) == Location.Body
			&& context.Attribute.BodyFormat == BodyFormat.String
			&& context.Request is IRestPatch;
	}

	/// <inheritdoc/>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership of the content passes to the request message (or to its multipart content), which disposes it with the message.")]
	public ValueTask ComposeAsync(RestRequestContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		cancellationToken.ThrowIfCancellationRequested();

		if (!CanCompose(context))
		{
			throw new InvalidOperationException("The current composer cannot compose the given request context.");
		}

		Collection<PatchOperation> operations = [];
		foreach (IPatchOperation operation in ((IRestPatch)context.Request).PatchOperations)
		{
			operations.Add(operation.GetOperation());
		}

		StringContent content = new(
			JsonSerializer.Serialize(operations, s_patchOperationsTypeInfo),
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
}
