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
/// Defines a handler for post-processing a stream request and its async-enumerable response.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
public interface IStreamPipelinePostBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <summary>
	/// Processes the request and the async-enumerable response after handler execution.
	/// </summary>
	/// <param name="request">The request that was processed.</param>
	/// <param name="response">The async-enumerable response from the handler.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>A potentially wrapped async-enumerable sequence.</returns>
	Collections.Generic.IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		Collections.Generic.IAsyncEnumerable<TResponse> response,
		CancellationToken cancellationToken = default);
}
