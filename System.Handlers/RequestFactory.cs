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

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace System.Handlers;

/// <summary>
/// The default <see cref="IRequestProvider"/>: one frozen map from request type to resolver, built once for the
/// container (the provider is registered as a singleton).
/// </summary>
/// <param name="serviceProvider">The root provider handed to the resolvers.</param>
/// <param name="requestResolvers">The registered resolvers; the last registration for a request type wins.</param>
internal sealed class RequestFactory(
	IServiceProvider serviceProvider,
	IEnumerable<IRequestResolver> requestResolvers) : IRequestProvider
{
	private readonly FrozenDictionary<Type, IRequestResolver> _resolversByType = BuildResolverMap(requestResolvers);

	[Obsolete("Use the typed overloads.")]
	public Delegate? TryGetHandler(Type requestType) => Find(requestType);

	[Obsolete("Use the typed overload.")]
	public Delegate? TryGetHandler<TResponse>(Type requestType) => Find(requestType);

	[Obsolete("Use the typed overload.")]
	public Delegate? TryGetStreamHandler<TResponse>(Type requestType) => Find(requestType);

	[Obsolete("Use the typed overload.")]
	public Delegate? TryGetStreamPagedHandler<TResponse>(Type requestType) => Find(requestType);

	public bool TryGetHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler) =>
		(handler = Find(requestType) as Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>) is not null;

	public bool TryGetStreamHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler) =>
		(handler = Find(requestType) as Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>) is not null;

	public bool TryGetStreamPagedHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler) =>
		(handler = Find(requestType) as Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>) is not null;

	// Last registration wins. ToDictionary throws on a duplicate key, and duplicates are easy to
	// produce: AddXRequestHandler registers a resolver unconditionally, so calling it explicitly for
	// a handler that assembly scanning also finds threw ArgumentException on every resolution of
	// IRequestProvider — far from the registration that caused it.
	private static FrozenDictionary<Type, IRequestResolver> BuildResolverMap(IEnumerable<IRequestResolver> resolvers)
	{
		Dictionary<Type, IRequestResolver> map = [];

		foreach (IRequestResolver resolver in resolvers)
		{
			map[resolver.RequestType] = resolver;
		}

		return map.ToFrozenDictionary();
	}

	private Delegate? Find(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType);

		return _resolversByType.TryGetValue(requestType, out IRequestResolver? resolver)
			? resolver.Resolve(serviceProvider)
			: null;
	}
}
