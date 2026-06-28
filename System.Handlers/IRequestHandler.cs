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
/// Defines a handler for processing void requests of type <typeparamref name="TRequest"/>.
/// </summary>
/// <typeparam name="TRequest">The type of request to be handled. Must implement <see cref="IRequest"/>.</typeparam>
public interface IRequestHandler<TRequest>
	where TRequest : class, IRequest
{
	/// <summary>
	/// Asynchronously handles the specified request.
	/// </summary>
	/// <param name="request">The request to be processed. Cannot be null.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. 
	/// The default value is <see cref="CancellationToken.None"/>.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="request"/> is null.</exception>
	ValueTask HandleAsync(
		TRequest request,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for processing requests of type <typeparamref name="TRequest"/> and returning a result of type
/// <typeparamref name="TResponse"/>.
/// </summary>
/// <typeparam name="TRequest">The type of request to be handled. Must implement <see cref="IRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned after processing the request.</typeparam>
public interface IRequestHandler<in TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	/// <summary>
	/// Asynchronously handles the specified request and returns the response.
	/// </summary>
	/// <param name="request">The request to be processed. Cannot be null.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. 
	/// The default value is <see cref="CancellationToken.None"/>.</param>
	/// <returns>A task representing the asynchronous operation. The task result contains the response of type
	/// <typeparamref name="TResponse"/>.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="request"/> is null.</exception>
	ValueTask<TResponse> HandleAsync(
		TRequest request,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for processing stream requests and producing an asynchronous sequence of responses.
/// </summary>
/// <typeparam name="TRequest">The type of request to be handled. Must implement <see cref="IStreamRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
public interface IStreamRequestHandler<in TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <summary>
	/// Asynchronously handles the specified stream request and returns an async-enumerable sequence.
	/// </summary>
	/// <param name="request">The request to be processed. Cannot be null.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	/// <returns>An <see cref="Collections.Generic.IAsyncEnumerable{T}"/> of <typeparamref name="TResponse"/> items.</returns>
	Collections.Generic.IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for processing paged stream requests and producing an asynchronous paged sequence of responses.
/// </summary>
/// <typeparam name="TRequest">The type of request to be handled. Must implement <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
public interface IStreamPagedRequestHandler<in TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <summary>
	/// Asynchronously handles the specified paged stream request and returns an async-paged-enumerable sequence.
	/// </summary>
	/// <param name="request">The request to be processed. Cannot be null.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
	/// <returns>An <see cref="Collections.Generic.IAsyncPagedEnumerable{T}"/> of <typeparamref name="TResponse"/> items.</returns>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest request,
		CancellationToken cancellationToken = default);
}
