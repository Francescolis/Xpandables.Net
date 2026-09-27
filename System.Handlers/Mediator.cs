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

internal sealed class Mediator(IServiceProvider provider, IRequestProvider requestProvider) : IMediator
{
	public async ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest
	{
		ArgumentNullException.ThrowIfNull(request);

		// The scope must remain ambient for the whole pipeline, not just until the ValueTask is
		// handed back, so this method awaits rather than returning the task directly.
		using IDisposable? scope = PipelineServices.EnterScope(provider);

		await RequestPipelineCache<TRequest>
			.HandlerAsync(provider, request, cancellationToken)
			.ConfigureAwait(false);
	}

	public async ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		return await RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken)
			.ConfigureAwait(false);
	}

	public async ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		Type requestType = request.GetType();

		if (!requestProvider.TryGetHandler(requestType, out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler))
		{
			throw new InvalidOperationException(
				$"No handler registered for request type '{requestType.FullName}' returning '{typeof(TResponse).FullName}'. " +
				"Ensure the request handler is registered using AddXRequestHandler<TRequest, TResponse, THandler>() or the source generator.");
		}

		return await handler(provider, request, cancellationToken).ConfigureAwait(false);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		// The pipeline is built at the call, so a missing handler fails here; a stream is consumed after this method
		// returns, so the wrapper re-establishes the scope around each step of the enumeration.
		IAsyncEnumerable<TResponse> stream = StreamPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);

		return ScopedAsyncEnumerable.Create(provider, stream, cancellationToken);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		Type requestType = request.GetType();

		if (!requestProvider.TryGetStreamHandler(requestType, out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler))
		{
			throw new InvalidOperationException(
				$"No stream handler registered for request type '{requestType.FullName}' streaming '{typeof(TResponse).FullName}'. " +
				"Ensure the stream request handler is registered using AddXStreamRequestHandler<TRequest, TResponse, THandler>() or the source generator.");
		}

		return ScopedAsyncEnumerable.Create(provider, handler(provider, request, cancellationToken), cancellationToken);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		// The pipeline is built eagerly under the scope; the wrapper re-establishes it for the
		// deferred enumeration and pagination calls that happen after this method returns.
		IAsyncPagedEnumerable<TResponse> paged = StreamPagedPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, paged);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		Type requestType = request.GetType();

		if (!requestProvider.TryGetStreamPagedHandler(requestType, out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler))
		{
			throw new InvalidOperationException(
				$"No paged stream handler registered for request type '{requestType.FullName}' streaming '{typeof(TResponse).FullName}'. " +
				"Ensure the paged stream request handler is registered using AddXStreamPagedRequestHandler<TRequest, TResponse, THandler>() or the source generator.");
		}

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, handler(provider, request, cancellationToken));
	}
}
