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
using System.Text.Json.Serialization;

namespace System.Rests;

/// <summary>
/// Defines an operation for the PATCH method.
/// </summary>
public interface IPatchOperation
{
	internal PatchOperation GetOperation();
}

/// <summary>
/// Helper used to implement the <see cref="IRestPatch"/> interface.
/// </summary>
/// <typeparam name="TRecord">The target patch record type.</typeparam>
public abstract record RestContentPatch<TRecord> : IRestPatch
	where TRecord : RestContentPatch<TRecord>
{
	/// <summary>
	/// Applies the <see cref="PatchOperationsBuilder"/> to the current instance.
	/// </summary>
	public Collection<IPatchOperation> PatchOperations => PatchOperationsBuilder((TRecord)this);

	/// <summary>
	/// Provides with a method to build operations.
	/// </summary>
	public required Func<TRecord, Collection<IPatchOperation>> PatchOperationsBuilder { get; init; }
}

/// <summary>
/// Represents a single operation to be applied to a JSON document as part of a JSON Patch request.
/// </summary>
/// <remarks>A PatchOperation specifies the type of modification (such as add, remove, replace, move, or copy),
/// the target location within the JSON document, and, if applicable, the value to use or the source location. This type
/// is typically used to construct a sequence of operations that describe changes to be made to a JSON resource,
/// following the JSON Patch (RFC 6902) specification.</remarks>
public sealed record PatchOperation : IPatchOperation
{
	/// <summary>
	/// Gets the operation code associated with the message or request.
	/// </summary>
	[JsonPropertyName("op")]
	public string Op { get; init; } = default!;

	/// <summary>
	/// Gets the string containing the source location within the JSON document for operations that require it (e.g., move, copy).
	/// </summary>
	[JsonPropertyName("from"),
		JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public string? From { get; init; }

	/// <summary>
	/// Gets the target location within the JSON document where the operation is to be applied.
	/// </summary>
	[JsonPropertyName("path")]
	public string Path { get; init; }

	/// <summary>
	/// Gets the content value associated with the operation, if applicable.
	/// </summary>
	/// <remarks>Always written, <see langword="null"/> included: RFC 6902 requires the member for an <c>add</c>, a
	/// <c>replace</c> and a <c>test</c>, and the other operations ignore it.</remarks>
	[JsonPropertyName("value")]
	public object? Value { get; init; }

	/// <summary>
	/// Initializes a new instance of the PatchOperation class with the specified operation type and target path.
	/// </summary>
	/// <param name="op">The type of patch operation to perform, such as "add", "remove", or "replace". Cannot be null or empty.</param>
	/// <param name="path">The JSON Pointer path that identifies the target location for the operation. Cannot be null or empty.</param>
	/// <remarks>Set <see cref="From"/> (for a <c>move</c> or a <c>copy</c>) and <see cref="Value"/> (for an <c>add</c>,
	/// a <c>replace</c> or a <c>test</c>) with an object initializer, or build the operation with
	/// <see cref="RestSettings.Patch"/>.</remarks>
	public PatchOperation(string op, string path)
	{
		Op = op;
		Path = path;
	}

	/// <summary>
	/// Returns the current patch operation instance.
	/// </summary>
	/// <returns>The current instance of the patch operation.</returns>
	PatchOperation IPatchOperation.GetOperation() => this;
}

/// <summary>
/// Provides a source generation context for serializing and deserializing collections of PatchOperation objects using
/// System.Text.Json.
/// </summary>
/// <remarks>This context enables efficient, compile-time generation of JSON serialization logic for the
/// Collection{PatchOperation} type. Use this context with System.Text.Json serialization APIs to improve performance
/// and reduce runtime reflection overhead when working with PatchOperation collections.</remarks>
[JsonSerializable(typeof(Collection<PatchOperation>))]
[JsonSerializable(typeof(PatchOperation))]
public sealed partial class PatchOperationJsonContext : JsonSerializerContext { }
