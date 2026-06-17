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

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers;

/// <summary>
/// Provides a mediator implementation that dispatches requests to their corresponding handlers through a processing
/// pipeline.
/// </summary>
/// <param name="provider">The service provider used to resolve request handlers and pipeline behaviors.</param>
public sealed class Mediator(IServiceProvider provider) : IMediator
{
	/// <inheritdoc />
	public async ValueTask<TResponse> SendAsync<TRequest, TResponse>(
		TRequest request,
		CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		IRequestHandler<TRequest, TResponse> handler = provider.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
		IPipelineBehavior<TRequest, TResponse>[] behaviors = provider.GetServices<IPipelineBehavior<TRequest, TResponse>>()
			.Reverse()
			.ToArray();

		RequestHandler<TResponse> pipeline = () => handler.HandleAsync(request, cancellationToken);

		foreach (IPipelineBehavior<TRequest, TResponse>? behavior in behaviors)
		{
			RequestHandler<TResponse> next = pipeline;
			pipeline = () => behavior.HandleAsync(request, next, cancellationToken);
		}

		return await pipeline().ConfigureAwait(false);
	}

	/// <inheritdoc />
	[RequiresDynamicCode("This method uses dynamic code generation which may not be supported in all environments.")]
	public async ValueTask<TResponse> SendAsync<TResponse>(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		Type handlerWrapperType = typeof(RequestHandlerWrapper<,>).MakeGenericType(request.GetType(), typeof(TResponse));
		var handler = (IRequestHandlerWrapper<TResponse>)provider.GetRequiredService(handlerWrapperType);

		return await handler.HandleAsync(request, cancellationToken).ConfigureAwait(false);
	}
}
