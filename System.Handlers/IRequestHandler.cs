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
