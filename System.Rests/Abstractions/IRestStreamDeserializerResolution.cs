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
namespace System.Rests.Abstractions;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member

/// <summary>
/// Resolves a stream deserializer for a specific result type.
/// </summary>
public interface IRestStreamDeserializerResolver
{
	Type TargetType { get; }

	IRestStreamDeserializer? Resolve(IServiceProvider serviceProvider);
}

/// <summary>
/// Resolves a typed stream deserializer for a specific result type.
/// </summary>
public interface IRestStreamDeserializerResolver<TResult> : IRestStreamDeserializerResolver
	where TResult : notnull
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "<Pending>")]
	Type IRestStreamDeserializerResolver.TargetType => typeof(TResult);
}

/// <summary>
/// Resolves a paged stream deserializer for a specific result type.
/// </summary>
public interface IRestStreamPagedDeserializerResolver
{
	Type TargetType { get; }

	IRestStreamPagedDeserializer? Resolve(IServiceProvider serviceProvider);
}

/// <summary>
/// Resolves a typed paged stream deserializer for a specific result type.
/// </summary>
public interface IRestStreamPagedDeserializerResolver<TResult> : IRestStreamPagedDeserializerResolver
	where TResult : notnull
{
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "<Pending>")]
	Type IRestStreamPagedDeserializerResolver.TargetType => typeof(TResult);
}

/// <summary>
/// Factory used to create stream deserializers by result type.
/// </summary>
public interface IRestStreamDeserializerFactory
{
	IRestStreamDeserializer? CreateDeserializer(Type type);

	IRestStreamDeserializer<TResult>? CreateDeserializer<TResult>()
		where TResult : notnull;
}

/// <summary>
/// Factory used to create paged stream deserializers by result type.
/// </summary>
public interface IRestStreamPagedDeserializerFactory
{
	IRestStreamPagedDeserializer? CreateDeserializer(Type type);

	IRestStreamPagedDeserializer<TResult>? CreateDeserializer<TResult>()
		where TResult : notnull;
}

/// <summary>
/// Provider used to retrieve stream deserializers by result type.
/// </summary>
public interface IRestStreamDeserializerProvider
{
	IRestStreamDeserializer? TryGetDeserializer(Type type);

	IRestStreamDeserializer<TResult>? TryGetDeserializer<TResult>()
		where TResult : notnull;
}

/// <summary>
/// Provider used to retrieve paged stream deserializers by result type.
/// </summary>
public interface IRestStreamPagedDeserializerProvider
{
	IRestStreamPagedDeserializer? TryGetDeserializer(Type type);

	IRestStreamPagedDeserializer<TResult>? TryGetDeserializer<TResult>()
		where TResult : notnull;
}

#pragma warning restore CS1591
