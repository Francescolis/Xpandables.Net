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
public sealed class RequestDispatcher<TRequest, TResponse>
	: IRequestDispatcher
	where TRequest : class, IRequest<TResponse>
{
	/// <inheritdoc/>
	public Type RequestType => typeof(TRequest);

	/// <inheritdoc/>
	public async ValueTask<object?> Dispatch(
		object request,
		IServiceProvider provider,
		CancellationToken cancellationToken)
	{
		var typedRequest = (TRequest)request;

		TResponse? result = await RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, typedRequest, cancellationToken)
			.ConfigureAwait(false);

		return result;
	}
}
