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
/// Provides type-safe resolvers for retrieving request handlers for specific request types.
/// These resolvers avoid reflection and improve performance when the request type is known at compilation time.
/// </summary>
/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> without
/// <c>AddXMediator</c>, the delegate then looks them up at each call.</param>
internal sealed class RequestResolver<TRequest, TResponse>(PipelineShapes? shapes = null) : IRequestResolver<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	private readonly Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>> _handler =
		RequestPipelineCacheAdapter.CreateRequestHandler<TRequest, TResponse>(shapes);

	public Type RequestType => typeof(TRequest);

	public Delegate? Resolve(IServiceProvider serviceProvider)
	{
		return _handler;
	}
}

/// <summary>
/// Provides type-safe resolvers for retrieving stream request handlers for specific stream request types.
/// </summary>
/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> without
/// <c>AddXMediator</c>, the delegate then looks them up at each call.</param>
internal sealed class StreamRequestResolver<TRequest, TResponse>(PipelineShapes? shapes = null) : IStreamRequestResolver<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	private readonly Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>> _handler =
		RequestPipelineCacheAdapter.CreateStreamHandler<TRequest, TResponse>(shapes);

	public Type RequestType => typeof(TRequest);

	public Delegate? Resolve(IServiceProvider serviceProvider)
	{
		return _handler;
	}
}

/// <summary>
/// Provides type-safe resolvers for retrieving paged stream request handlers for specific paged stream request types.
/// </summary>
/// <param name="shapes">The container's pipeline shapes, held by the delegate; <see langword="null"/> without
/// <c>AddXMediator</c>, the delegate then looks them up at each call.</param>
internal sealed class StreamPagedRequestResolver<TRequest, TResponse>(PipelineShapes? shapes = null) : IStreamPagedRequestResolver<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	private readonly Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>> _handler =
		RequestPipelineCacheAdapter.CreateStreamPagedHandler<TRequest, TResponse>(shapes);

	public Type RequestType => typeof(TRequest);

	public Delegate? Resolve(IServiceProvider serviceProvider)
	{
		return _handler;
	}
}
