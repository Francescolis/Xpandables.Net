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

namespace System.Handlers;

internal sealed class RequestHandlerWrapper<TRequest, TResponse>(
	IRequestHandler<TRequest, TResponse> handler)
	: IRequestHandlerWrapper<TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public async ValueTask<TResponse> HandleAsync(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		if (RequestScopeAccessor.Current is null)
		{
			throw new InvalidOperationException("Request scope is not available. Ensure that the request is being handled within a valid request scope.");
		}

		IPipelineBehavior<TRequest, TResponse>[] behaviors = RequestScopeAccessor.Current.GetServices<IPipelineBehavior<TRequest, TResponse>>()
			.Reverse()
			.ToArray();

		RequestHandler<TResponse> pipeline = () => handler.HandleAsync((TRequest)request, cancellationToken);

		foreach (IPipelineBehavior<TRequest, TResponse>? behavior in behaviors)
		{
			RequestHandler<TResponse> next = pipeline;
			pipeline = () => behavior.HandleAsync((TRequest)request, next, cancellationToken);
		}

		return await pipeline().ConfigureAwait(false);
	}
}
