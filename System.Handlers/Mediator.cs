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

/// <summary>
/// Provides a mediator implementation that dispatches requests to their corresponding handlers through a processing
/// pipeline.
/// </summary>
/// <param name="provider">The service provider used to resolve request handlers and pipeline behaviors.</param>
internal sealed class Mediator(IServiceProvider provider) : IMediator
{
	/// <inheritdoc />
	public ValueTask<TResponse> SendAsync<TRequest, TResponse>(
		TRequest request,
		CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		return RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	/// <inheritdoc />
	public ValueTask<TResponse> SendAsync<TResponse>(
		IRequest<TResponse> request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		IRequestDispatcher<TResponse> dispatcher =
			provider.GetRequiredService<IRequestDispatcher<TResponse>>();

		return dispatcher.Dispatch(request, cancellationToken);
	}
}
