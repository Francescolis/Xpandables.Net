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
/// Dispatches requests of a specific type through a request processing pipeline.	
/// </summary>
/// <typeparam name="TRequest">The request type. Must implement <see cref="IRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The response type returned by the request.</typeparam>
internal sealed class RequestDispatcher<TRequest, TResponse>(IServiceProvider provider)
	: IRequestDispatcher<TResponse>
	where TRequest : class, IRequest<TResponse>
{
	/// <inheritdoc/>
	public ValueTask<TResponse> Dispatch(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		return RequestPipelineCache<TRequest, TResponse>.HandlerAsync(provider, (TRequest)request, cancellationToken);
	}
}
