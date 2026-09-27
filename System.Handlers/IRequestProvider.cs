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

namespace System.Handlers;

/// <summary>
/// Defines a mechanism for retrieving request handlers for specific types that require handling.
/// </summary>
/// <remarks>
/// Implementations of this interface provide access to request handlers that can be used to process requests
/// at runtime. This is typically used in scenarios where handler logic needs to be applied dynamically based on the
/// type of the request.
/// </remarks>
public interface IRequestProvider
{
	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type.
	/// </summary>
	/// <param name="requestType">The type of the request for which to retrieve a handler. Cannot be null.</param>
	/// <returns>A handler delegate for the specified request type if one is available; otherwise, null.</returns>
	[Obsolete("Use the typed TryGetHandler<TResponse>(Type, out ...), TryGetStreamHandler<TResponse>(Type, out ...) or TryGetStreamPagedHandler<TResponse>(Type, out ...).")]
	Delegate? TryGetHandler(Type requestType);

	/// <summary>
	/// Attempts to retrieve a handler delegate for the specified request type with a response.
	/// </summary>
	/// <param name="requestType">The type of the request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The response type produced by the handler.</typeparam>
	/// <returns>A handler delegate for the specified request type if one is available; otherwise, null.</returns>
	[Obsolete("Use the typed TryGetHandler<TResponse>(Type, out ...) overload.")]
	Delegate? TryGetHandler<TResponse>(Type requestType);

	/// <summary>
	/// Attempts to retrieve a stream handler delegate for the specified stream request type.
	/// </summary>
	/// <param name="requestType">The type of the stream request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The item type produced by the stream handler.</typeparam>
	/// <returns>A stream handler delegate for the specified request type if one is available; otherwise, null.</returns>
	[Obsolete("Use the typed TryGetStreamHandler<TResponse>(Type, out ...) overload.")]
	Delegate? TryGetStreamHandler<TResponse>(Type requestType);

	/// <summary>
	/// Attempts to retrieve a paged stream handler delegate for the specified paged stream request type.
	/// </summary>
	/// <param name="requestType">The type of the paged stream request for which to retrieve a handler. Cannot be null.</param>
	/// <typeparam name="TResponse">The item type produced by the paged stream handler.</typeparam>
	/// <returns>A paged stream handler delegate for the specified request type if one is available; otherwise, null.</returns>
	[Obsolete("Use the typed TryGetStreamPagedHandler<TResponse>(Type, out ...) overload.")]
	Delegate? TryGetStreamPagedHandler<TResponse>(Type requestType);

	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a request of type <paramref name="requestType"/>.
	/// </summary>
	/// <remarks>The default implementation calls the untyped lookup and keeps a delegate of the expected type;
	/// implementations override it to skip that lookup.</remarks>
	/// <typeparam name="TResponse">The response type produced by the handler.</typeparam>
	/// <param name="requestType">The concrete request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a handler is registered; otherwise, <see langword="false"/>.</returns>
	bool TryGetHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler)
	{
#pragma warning disable CS0618 // The typed member is the replacement; it adapts implementations of the untyped one.
		handler = TryGetHandler<TResponse>(requestType) as Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>;
#pragma warning restore CS0618
		return handler is not null;
	}

	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a stream request of type <paramref name="requestType"/>.
	/// </summary>
	/// <remarks>The default implementation calls the untyped lookup and keeps a delegate of the expected type;
	/// implementations override it to skip that lookup.</remarks>
	/// <typeparam name="TResponse">The item type produced by the stream handler.</typeparam>
	/// <param name="requestType">The concrete stream request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a stream handler is registered; otherwise, <see langword="false"/>.</returns>
	bool TryGetStreamHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler)
	{
#pragma warning disable CS0618 // The typed member is the replacement; it adapts implementations of the untyped one.
		handler = TryGetStreamHandler<TResponse>(requestType) as Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>;
#pragma warning restore CS0618
		return handler is not null;
	}

	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a paged stream request of type
	/// <paramref name="requestType"/>.
	/// </summary>
	/// <remarks>The default implementation calls the untyped lookup and keeps a delegate of the expected type;
	/// implementations override it to skip that lookup.</remarks>
	/// <typeparam name="TResponse">The item type produced by the paged stream handler.</typeparam>
	/// <param name="requestType">The concrete paged stream request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a paged stream handler is registered; otherwise, <see langword="false"/>.</returns>
	bool TryGetStreamPagedHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler)
	{
#pragma warning disable CS0618 // The typed member is the replacement; it adapts implementations of the untyped one.
		handler = TryGetStreamPagedHandler<TResponse>(requestType) as Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>;
#pragma warning restore CS0618
		return handler is not null;
	}
}
