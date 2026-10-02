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
/// type of the request. The default implementation returns <see langword="false"/> when no handler of the asked kind
/// (request, stream or paged stream) is registered for the type, and throws <see cref="InvalidOperationException"/>
/// naming the registered response type when one is registered for another response type (a request sent through a
/// covariant view, such as an <c>IRequest&lt;object&gt;</c> holding an <c>IRequest&lt;Order&gt;</c>).
/// </remarks>
public interface IRequestProvider
{
	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a request of type <paramref name="requestType"/>.
	/// </summary>
	/// <typeparam name="TResponse">The response type produced by the handler.</typeparam>
	/// <param name="requestType">The concrete request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a handler is registered; otherwise, <see langword="false"/>.</returns>
	/// <exception cref="InvalidOperationException">A handler of this kind is registered for <paramref name="requestType"/> with
	/// another response type (a request sent through a covariant view).</exception>
	bool TryGetHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler);

	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a stream request of type <paramref name="requestType"/>.
	/// </summary>
	/// <typeparam name="TResponse">The item type produced by the stream handler.</typeparam>
	/// <param name="requestType">The concrete stream request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a stream handler is registered; otherwise, <see langword="false"/>.</returns>
	/// <exception cref="InvalidOperationException">A handler of this kind is registered for <paramref name="requestType"/> with
	/// another response type (a request sent through a covariant view).</exception>
	bool TryGetStreamHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler);

	/// <summary>
	/// Attempts to retrieve the pipeline delegate that dispatches a paged stream request of type
	/// <paramref name="requestType"/>.
	/// </summary>
	/// <typeparam name="TResponse">The item type produced by the paged stream handler.</typeparam>
	/// <param name="requestType">The concrete paged stream request type. Cannot be null.</param>
	/// <param name="handler">The delegate, when one is registered for <paramref name="requestType"/>.</param>
	/// <returns><see langword="true"/> when a paged stream handler is registered; otherwise, <see langword="false"/>.</returns>
	/// <exception cref="InvalidOperationException">A handler of this kind is registered for <paramref name="requestType"/> with
	/// another response type (a request sent through a covariant view).</exception>
	bool TryGetStreamPagedHandler<TResponse>(
		Type requestType,
		[NotNullWhen(true)] out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler);
}
