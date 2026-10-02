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
/// Defines a handler for managing exceptions that occur during the processing of a void request.
/// </summary>
/// <typeparam name="TRequest">The type of the request being processed. Must implement <see cref="IRequest"/>.</typeparam>
[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "An exception *handler*, not an exception type: the name says what it handles.")]
public interface IRequestHandlerException<TRequest>
	where TRequest : class, IRequest
{
	/// <summary>
	/// Handles exceptions that occur during the processing of the specified request.
	/// </summary>
	/// <param name="request">The request being processed.</param>
	/// <param name="exception">The exception that occurred during processing.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. 
	/// The default value is <see cref="CancellationToken.None"/>.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	ValueTask HandleAsync(
		TRequest request,
		Exception exception,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for managing exceptions that occur during the processing of a response, stream or paged stream
/// request.
/// </summary>
/// <typeparam name="TRequest">The type of the request being processed: an <see cref="IRequest{TResponse}"/>,
/// <see cref="IStreamRequest{TResponse}"/> or <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The response type, or the item type of a stream or paged stream.</typeparam>
[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "An exception *handler*, not an exception type: the name says what it handles.")]
public interface IRequestHandlerException<TRequest, TResponse>
	where TRequest : class, IRequestBase
{
	/// <summary>
	/// Handles exceptions that occur during the processing of the specified request.
	/// </summary>
	/// <param name="request">The request being processed.</param>
	/// <param name="exception">The exception that occurred during processing.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. 
	/// The default value is <see cref="CancellationToken.None"/>.</param>
	/// <returns>A task representing the asynchronous operation. The task result becomes the response of a response
	/// request, or the one item that ends a stream or paged stream.</returns>
	ValueTask<TResponse> HandleAsync(
		TRequest request,
		Exception exception,
		CancellationToken cancellationToken = default);
}
