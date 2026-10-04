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
/// Provides adapters for invoking static pipeline caches with dynamic request types.
/// This enables AOT-safe dispatch without reflection by creating typed delegates at DI registration time.
/// </summary>
internal static class RequestPipelineCacheAdapter
{
	/// <summary>
	/// Creates a handler delegate for a request with response, using the static pipeline cache for the specific type.
	/// </summary>
	/// <typeparam name="TRequest">The concrete request type implementing IRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> to look them up at
	/// each call.</param>
	/// <returns>A delegate that runs the pipeline of <typeparamref name="TRequest"/>.</returns>
	public static Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>> CreateRequestHandler<TRequest, TResponse>(
		PipelineShapes? shapes = null)
		where TRequest : class, IRequest<TResponse>
	{
		return shapes is null
			? static (provider, request, ct) => RequestPipelineCache<TRequest, TResponse>.HandlerAsync(provider, (TRequest)request, ct)
			: (provider, request, ct) => RequestPipelineCache<TRequest, TResponse>.SendAsync(provider, shapes, (TRequest)request, ct);
	}

	/// <summary>
	/// Creates a handler delegate for a stream request, using the static pipeline cache for the specific type.
	/// </summary>
	/// <typeparam name="TRequest">The concrete stream request type implementing IStreamRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response item type.</typeparam>
	/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> to look them up at
	/// each call.</param>
	/// <returns>A delegate that composes the pipeline of <typeparamref name="TRequest"/>.</returns>
	public static Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>> CreateStreamHandler<TRequest, TResponse>(
		PipelineShapes? shapes = null)
		where TRequest : class, IStreamRequest<TResponse>
	{
		return shapes is null
			? static (provider, request, ct) => StreamPipelineCache<TRequest, TResponse>.HandlerAsync(provider, (TRequest)request, ct)
			: (provider, request, ct) => StreamPipelineCache<TRequest, TResponse>.Create(provider, shapes, (TRequest)request, ct);
	}

	/// <summary>
	/// Creates a handler delegate for a paged stream request, using the static pipeline cache for the specific type.
	/// </summary>
	/// <typeparam name="TRequest">The concrete paged stream request type implementing IStreamPagedRequest{TResponse}.</typeparam>
	/// <typeparam name="TResponse">The response item type.</typeparam>
	/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> to look them up at
	/// each call.</param>
	/// <returns>A delegate that composes the pipeline of <typeparamref name="TRequest"/>.</returns>
	public static Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>> CreateStreamPagedHandler<TRequest, TResponse>(
		PipelineShapes? shapes = null)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		return shapes is null
			? static (provider, request, ct) => StreamPagedPipelineCache<TRequest, TResponse>.HandlerAsync(provider, (TRequest)request, ct)
			: (provider, request, ct) => StreamPagedPipelineCache<TRequest, TResponse>.Create(provider, shapes, (TRequest)request, ct);
	}
}
