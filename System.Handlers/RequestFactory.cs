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

namespace System.Handlers;

/// <summary>
/// Provides a factory for creating request handler delegates based on type information.
/// This class enables dynamic resolution of request handlers using registered services and custom request resolvers.
/// </summary>
/// <remarks>
/// This factory supports both direct service-based resolution and custom type-based resolution through
/// the provided request resolvers. It is intended for use in scenarios where handler types may be registered
/// dynamically or require custom resolution logic.
/// </remarks>
/// <param name="serviceProvider">The service provider used to resolve handler instances and dependencies.</param>
/// <param name="requestResolvers">A collection of request resolvers that map specific types to their corresponding handlers.</param>
internal sealed class RequestFactory(
	IServiceProvider serviceProvider,
	IEnumerable<IRequestResolver> requestResolvers) : IRequestProvider
{
	private readonly IServiceProvider _serviceProvider = serviceProvider;

	// Last registration wins. ToDictionary throws on a duplicate key, and duplicates are easy to
	// produce: AddXRequestHandler registers a resolver unconditionally, so calling it explicitly for
	// a handler that assembly scanning also finds threw ArgumentException on every resolution of
	// IRequestProvider — far from the registration that caused it.
	private readonly Dictionary<Type, IRequestResolver> _resolversByType = BuildResolverMap(requestResolvers);

	private static Dictionary<Type, IRequestResolver> BuildResolverMap(IEnumerable<IRequestResolver> resolvers)
	{
		Dictionary<Type, IRequestResolver> map = [];

		foreach (IRequestResolver resolver in resolvers)
		{
			map[resolver.RequestType] = resolver;
		}

		return map;
	}

	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type.
	/// </summary>
	public Delegate? TryGetHandler(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType, nameof(requestType));

		if (_resolversByType.TryGetValue(requestType, out IRequestResolver? resolver))
		{
			return resolver.Resolve(_serviceProvider);
		}

		return null;
	}

	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type with a response.
	/// </summary>
	public Delegate? TryGetHandler<TResponse>(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType, nameof(requestType));

		if (_resolversByType.TryGetValue(requestType, out IRequestResolver? resolver))
		{
			return resolver.Resolve(_serviceProvider);
		}

		return null;
	}

	/// <summary>
	/// Attempts to retrieve a stream handler delegate for the specified stream request type.
	/// </summary>
	public Delegate? TryGetStreamHandler<TResponse>(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType, nameof(requestType));

		if (_resolversByType.TryGetValue(requestType, out IRequestResolver? resolver))
		{
			return resolver.Resolve(_serviceProvider);
		}

		return null;
	}

	/// <summary>
	/// Attempts to retrieve a paged stream handler delegate for the specified paged stream request type.
	/// </summary>
	public Delegate? TryGetStreamPagedHandler<TResponse>(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType, nameof(requestType));

		if (_resolversByType.TryGetValue(requestType, out IRequestResolver? resolver))
		{
			return resolver.Resolve(_serviceProvider);
		}

		return null;
	}
}
