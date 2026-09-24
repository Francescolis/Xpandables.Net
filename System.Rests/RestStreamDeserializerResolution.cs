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
using Microsoft.Extensions.DependencyInjection;

namespace System.Rests;

/// <summary>
/// Default typed stream deserializer implementation that uses interface default methods.
/// </summary>
public sealed class DefaultRestStreamDeserializer<TResult> : IRestStreamDeserializer<TResult>
	where TResult : notnull
{
}

/// <summary>
/// Default typed paged stream deserializer implementation that uses interface default methods.
/// </summary>
public sealed class DefaultRestStreamPagedDeserializer<TResult> : IRestStreamPagedDeserializer<TResult>
	where TResult : notnull
{
}

/// <summary>
/// Resolves stream deserializers for a specific result type from dependency injection.
/// </summary>
public sealed class RestStreamDeserializerResolver<TResult> : IRestStreamDeserializerResolver<TResult>
	where TResult : notnull
{
	/// <inheritdoc/>
	public Type TargetType => typeof(TResult);

	/// <inheritdoc/>
	public IRestStreamDeserializer? Resolve(IServiceProvider serviceProvider) =>
		serviceProvider.GetService<IRestStreamDeserializer<TResult>>();
}

/// <summary>
/// Resolves paged stream deserializers for a specific result type from dependency injection.
/// </summary>
public sealed class RestStreamPagedDeserializerResolver<TResult> : IRestStreamPagedDeserializerResolver<TResult>
	where TResult : notnull
{
	/// <inheritdoc/>
	public Type TargetType => typeof(TResult);

	/// <inheritdoc/>
	public IRestStreamPagedDeserializer? Resolve(IServiceProvider serviceProvider) =>
		serviceProvider.GetService<IRestStreamPagedDeserializer<TResult>>();
}

/// <summary>
/// Factory for creating stream deserializers by result type.
/// </summary>
public sealed class RestStreamDeserializerFactory(
	IServiceProvider serviceProvider,
	IEnumerable<IRestStreamDeserializerResolver> resolvers) : IRestStreamDeserializerFactory
{
	/// <inheritdoc/>
	public IRestStreamDeserializer? CreateDeserializer(Type type) =>
		CreateDeserializer(type, serviceProvider);

	/// <inheritdoc/>
	/// <remarks>This factory is a singleton and was constructed with the root provider; resolving from
	/// the caller's services keeps a scoped or disposable transient deserializer out of the root.</remarks>
	public IRestStreamDeserializer? CreateDeserializer(Type type, IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(type);
		ArgumentNullException.ThrowIfNull(serviceProvider);
		IRestStreamDeserializerResolver? resolver = resolvers.FirstOrDefault(r => r.TargetType == type);
		return resolver?.Resolve(serviceProvider);
	}

	/// <inheritdoc/>
	public IRestStreamDeserializer<TResult>? CreateDeserializer<TResult>()
		where TResult : notnull =>
		serviceProvider.GetService<IRestStreamDeserializer<TResult>>();
}

/// <summary>
/// Factory for creating paged stream deserializers by result type.
/// </summary>
public sealed class RestStreamPagedDeserializerFactory(
	IServiceProvider serviceProvider,
	IEnumerable<IRestStreamPagedDeserializerResolver> resolvers) : IRestStreamPagedDeserializerFactory
{
	/// <inheritdoc/>
	public IRestStreamPagedDeserializer? CreateDeserializer(Type type) =>
		CreateDeserializer(type, serviceProvider);

	/// <inheritdoc/>
	/// <remarks>This factory is a singleton and was constructed with the root provider; resolving from
	/// the caller's services keeps a scoped or disposable transient deserializer out of the root.</remarks>
	public IRestStreamPagedDeserializer? CreateDeserializer(Type type, IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(type);
		ArgumentNullException.ThrowIfNull(serviceProvider);
		IRestStreamPagedDeserializerResolver? resolver = resolvers.FirstOrDefault(r => r.TargetType == type);
		return resolver?.Resolve(serviceProvider);
	}

	/// <inheritdoc/>
	public IRestStreamPagedDeserializer<TResult>? CreateDeserializer<TResult>()
		where TResult : notnull =>
		serviceProvider.GetService<IRestStreamPagedDeserializer<TResult>>();
}

/// <summary>
/// Provider that retrieves stream deserializers through a factory abstraction.
/// </summary>
public sealed class RestStreamDeserializerProvider(
	IRestStreamDeserializerFactory factory) : IRestStreamDeserializerProvider
{
	/// <inheritdoc/>
	public IRestStreamDeserializer? TryGetDeserializer(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);
		return factory.CreateDeserializer(type);
	}

	/// <inheritdoc/>
	public IRestStreamDeserializer? TryGetDeserializer(Type type, IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(type);
		return factory.CreateDeserializer(type, serviceProvider);
	}

	/// <inheritdoc/>
	public IRestStreamDeserializer<TResult>? TryGetDeserializer<TResult>()
		where TResult : notnull =>
		factory.CreateDeserializer<TResult>();
}

/// <summary>
/// Provider that retrieves paged stream deserializers through a factory abstraction.
/// </summary>
public sealed class RestStreamPagedDeserializerProvider(
	IRestStreamPagedDeserializerFactory factory) : IRestStreamPagedDeserializerProvider
{
	/// <inheritdoc/>
	public IRestStreamPagedDeserializer? TryGetDeserializer(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);
		return factory.CreateDeserializer(type);
	}

	/// <inheritdoc/>
	public IRestStreamPagedDeserializer? TryGetDeserializer(Type type, IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(type);
		return factory.CreateDeserializer(type, serviceProvider);
	}

	/// <inheritdoc/>
	public IRestStreamPagedDeserializer<TResult>? TryGetDeserializer<TResult>()
		where TResult : notnull =>
		factory.CreateDeserializer<TResult>();
}
