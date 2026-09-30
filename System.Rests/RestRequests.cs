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
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Rests;

/// <summary>
/// What is known of a request type at compile time: its <see cref="RestAttribute"/>, and the deserializer of the
/// elements of a streamed (or paged) response. The generator emits one per request type; nothing is read by reflection.
/// </summary>
/// <param name="requestType">The request type (an unbound generic definition for a generic request).</param>
/// <param name="attribute">Builds the request's attribute, or <see langword="null"/> when the request builds its own
/// (<see cref="IRestAttributeBuilder"/>).</param>
/// <param name="streamResultType">The element type of an <see cref="IRestRequestStream{TResult}"/>.</param>
/// <param name="streamDeserializer">Creates the deserializer of <paramref name="streamResultType"/>.</param>
/// <param name="pagedResultType">The element type of an <see cref="IRestRequestStreamPaged{TResult}"/>.</param>
/// <param name="pagedDeserializer">Creates the deserializer of <paramref name="pagedResultType"/>.</param>
public sealed class RestRequestMetadata(
	Type requestType,
	Func<RestAttribute>? attribute,
	Type? streamResultType = null,
	Func<IServiceProvider, IRestStreamDeserializer>? streamDeserializer = null,
	Type? pagedResultType = null,
	Func<IServiceProvider, IRestStreamPagedDeserializer>? pagedDeserializer = null)
{
	/// <summary>Gets the request type.</summary>
	public Type RequestType { get; } = requestType ?? throw new ArgumentNullException(nameof(requestType));

	/// <summary>Gets what builds the request's attribute (a new instance each call), if it has one.</summary>
	public Func<RestAttribute>? Attribute { get; } = attribute;

	/// <summary>Gets the element type of a streamed response.</summary>
	public Type? StreamResultType { get; } = streamResultType;

	/// <summary>Gets what creates the deserializer of <see cref="StreamResultType"/>.</summary>
	public Func<IServiceProvider, IRestStreamDeserializer>? StreamDeserializer { get; } = streamDeserializer;

	/// <summary>Gets the element type of a paged, streamed response.</summary>
	public Type? PagedResultType { get; } = pagedResultType;

	/// <summary>Gets what creates the deserializer of <see cref="PagedResultType"/>.</summary>
	public Func<IServiceProvider, IRestStreamPagedDeserializer>? PagedDeserializer { get; } = pagedDeserializer;
}

/// <summary>
/// The registry of request metadata. The generated module initializer of each assembly that declares requests
/// registers them; the library looks them up here instead of reflecting over the types.
/// </summary>
public static class RestRequests
{
	private static readonly ConcurrentDictionary<Type, RestRequestMetadata> _requests = new();
	private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, IRestStreamDeserializer>> _streams = new();
	private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, IRestStreamPagedDeserializer>> _paged = new();
	private static readonly ConcurrentDictionary<Module, bool> _probedModules = new();

	/// <summary>Registers the metadata of a request type. A type registered twice keeps its first metadata.</summary>
	/// <param name="metadata">The metadata.</param>
	/// <exception cref="ArgumentNullException"><paramref name="metadata"/> is <see langword="null"/>.</exception>
	public static void Register(RestRequestMetadata metadata)
	{
		ArgumentNullException.ThrowIfNull(metadata);
		if (_requests.ContainsKey(metadata.RequestType))
		{
			return;
		}

		// The element-type index first: a lookup that finds the request finds its deserializers too.
		if (metadata is { StreamResultType: { } streamType, StreamDeserializer: { } stream })
		{
			_ = _streams.TryAdd(streamType, stream);
		}

		if (metadata is { PagedResultType: { } pagedType, PagedDeserializer: { } paged })
		{
			_ = _paged.TryAdd(pagedType, paged);
		}

		_ = _requests.TryAdd(metadata.RequestType, metadata);
	}

	/// <summary>
	/// Returns the metadata of <paramref name="requestType"/> (or of its generic definition), running the module
	/// initializer of its assembly first if it has not run yet.
	/// </summary>
	/// <param name="requestType">The request type.</param>
	/// <param name="metadata">The metadata, when found.</param>
	/// <returns>Whether metadata is registered for the type.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="requestType"/> is <see langword="null"/>.</exception>
	public static bool TryGet(Type requestType, [NotNullWhen(true)] out RestRequestMetadata? metadata)
	{
		ArgumentNullException.ThrowIfNull(requestType);
		if (Find(requestType, out metadata))
		{
			return true;
		}

		// A module initializer runs before the first method of its module runs, not when one of its types is merely
		// named (a request may be built without calling any code of its assembly): run it once per module, then look
		// again. A module is marked after its initializer returned, so no concurrent lookup misses its registrations.
		Module module = requestType.Module;
		if (_probedModules.ContainsKey(module))
		{
			return false;
		}

		RuntimeHelpers.RunModuleConstructor(module.ModuleHandle);
		_ = _probedModules.TryAdd(module, true);
		return Find(requestType, out metadata);
	}

	/// <summary>
	/// Creates the deserializer of the elements of a streamed response, when a request of that element type is registered
	/// (the first one registered wins); the response composers look up the request's own metadata instead.
	/// </summary>
	internal static IRestStreamDeserializer? CreateStreamDeserializer(Type resultType, IServiceProvider serviceProvider) =>
		_streams.TryGetValue(resultType, out Func<IServiceProvider, IRestStreamDeserializer>? create) ? create(serviceProvider) : null;

	/// <summary>Creates the deserializer of the elements of a paged, streamed response, when one is registered.</summary>
	internal static IRestStreamPagedDeserializer? CreatePagedDeserializer(Type resultType, IServiceProvider serviceProvider) =>
		_paged.TryGetValue(resultType, out Func<IServiceProvider, IRestStreamPagedDeserializer>? create) ? create(serviceProvider) : null;

	private static bool Find(Type requestType, [NotNullWhen(true)] out RestRequestMetadata? metadata) =>
		_requests.TryGetValue(requestType, out metadata)
		|| (requestType.IsConstructedGenericType && _requests.TryGetValue(requestType.GetGenericTypeDefinition(), out metadata));
}
