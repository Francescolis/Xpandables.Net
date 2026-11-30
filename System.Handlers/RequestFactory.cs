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
/// The default <see cref="IRequestProvider"/>: one frozen map from request type to its resolvers, built once for the
/// container (the provider is registered as a singleton).
/// </summary>
/// <param name="serviceProvider">The root provider handed to the resolvers.</param>
/// <param name="requestResolvers">The registered resolvers; for one request type, the last registration of the asked
/// kind (request, stream or paged stream) wins.</param>
internal sealed class RequestFactory(
	IServiceProvider serviceProvider,
	IEnumerable<IRequestResolver> requestResolvers) : IRequestProvider
{
	private readonly FrozenDictionary<Type, IRequestResolver[]> _resolversByType = BuildResolverMap(requestResolvers);

	public bool TryGetHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler) =>
		(handler = Typed<Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>>(requestType, typeof(TResponse))) is not null;

	public bool TryGetStreamHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler) =>
		(handler = Typed<Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>>(requestType, typeof(TResponse))) is not null;

	public bool TryGetStreamPagedHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler) =>
		(handler = Typed<Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>>(requestType, typeof(TResponse))) is not null;

	// One request type can carry several resolvers: a type that is both a stream and a paged stream request has one of
	// each kind, and a custom IRequestResolver can sit next to the one AddXRequestHandler registers. The resolvers are
	// asked from the last registered to the first, and the first delegate of the asked form wins, so a resolver of
	// another kind never hides the one asked for.
	// A handler of the same form for another response type is not "no handler": a request sent through a
	// covariant view (an IRequest<object> holding an IRequest<Order>) finds its resolver, whose delegate is the
	// Func<IServiceProvider, IRequest<Order>, CancellationToken, ValueTask<Order>> form. Any other delegate (another
	// kind of request, a Task instead of a ValueTask, a delegate of a custom shape) is no handler.
	private TDelegate? Typed<TDelegate>(Type requestType, Type responseType)
		where TDelegate : Delegate
	{
		ArgumentNullException.ThrowIfNull(requestType);

		if (!_resolversByType.TryGetValue(requestType, out IRequestResolver[]? resolvers))
		{
			return null;
		}

		Type? registeredResponse = null;
		for (int index = resolvers.Length - 1; index >= 0; index--)
		{
			Delegate? found = resolvers[index].Resolve(serviceProvider);
			if (found is TDelegate typed)
			{
				return typed;
			}

			registeredResponse ??= found is null ? null : ResponseOfSameForm<TDelegate>(found);
		}

		return registeredResponse is null
			? null
			: throw new InvalidOperationException(
				$"The request type '{requestType}' is handled with the response type '{registeredResponse}', so it cannot be " +
				$"sent as a request returning '{responseType}'. Send it with the response type its handler returns.");
	}

	// The response type of a delegate of the asked form registered for another response type; otherwise null.
	private static Type? ResponseOfSameForm<TDelegate>(Delegate found)
		where TDelegate : Delegate
	{
		Type foundType = found.GetType();
		Type expectedType = typeof(TDelegate);
		if (!foundType.IsGenericType || foundType.GetGenericTypeDefinition() != expectedType.GetGenericTypeDefinition())
		{
			return null;
		}

		Type[] actual = foundType.GenericTypeArguments;
		Type[] expected = expectedType.GenericTypeArguments;
		if (actual[0] != expected[0] || actual[2] != expected[2]
			|| !SameDefinition(actual[1], expected[1]) || !SameDefinition(actual[3], expected[3]))
		{
			return null;
		}

		return actual[1].GenericTypeArguments[0];
	}

	private static bool SameDefinition(Type actual, Type expected) =>
		actual.IsGenericType && actual.GetGenericTypeDefinition() == expected.GetGenericTypeDefinition();

	// Every resolver of a request type is kept, in registration order; ToDictionary would throw ArgumentException on
	// the duplicate key at every resolution of IRequestProvider, far from the registration that caused it.
	private static FrozenDictionary<Type, IRequestResolver[]> BuildResolverMap(IEnumerable<IRequestResolver> resolvers)
	{
		Dictionary<Type, List<IRequestResolver>> map = [];

		foreach (IRequestResolver resolver in resolvers)
		{
			if (!map.TryGetValue(resolver.RequestType, out List<IRequestResolver>? list))
			{
				map[resolver.RequestType] = list = [];
			}

			list.Add(resolver);
		}

		return map.ToFrozenDictionary(static entry => entry.Key, static entry => entry.Value.ToArray());
	}
}
