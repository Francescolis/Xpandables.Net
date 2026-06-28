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
	public ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		return RequestPipelineCache<TRequest>
			.HandlerAsync(provider, request, cancellationToken);
	}

	public ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		return RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	public ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		Type requestType = request.GetType();

		Delegate? handler = requestProvider.TryGetHandler<TResponse>(requestType) ?? throw new InvalidOperationException(
				$"No handler registered for request type '{requestType.FullName}'. " +
				"Ensure the request handler is registered using AddXHandler<TRequest, TResponse, THandler>() or the source generator.");

		if (handler is not Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>> typedHandler)
		{
			throw new InvalidOperationException(
				$"Invalid handler type for request '{requestType.FullName}'. Handler must be a request handler.");
		}

		return typedHandler(provider, request, cancellationToken);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		return StreamPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		Type requestType = request.GetType();

		Delegate? handler = requestProvider.TryGetStreamHandler<TResponse>(requestType) ?? throw new InvalidOperationException(
				$"No stream handler registered for request type '{requestType.FullName}'. " +
				"Ensure the stream request handler is registered using AddXHandler<TRequest, TResponse, THandler>() or the source generator.");

		if (handler is not Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>> typedHandler)
		{
			throw new InvalidOperationException(
				$"Invalid handler type for stream request '{requestType.FullName}'. Handler must be a stream request handler.");
		}

		return typedHandler(provider, request, cancellationToken);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		return StreamPagedPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		Type requestType = request.GetType();

		Delegate? handler = requestProvider.TryGetStreamPagedHandler<TResponse>(requestType) ?? throw new InvalidOperationException(
				$"No paged stream handler registered for request type '{requestType.FullName}'. " +
				"Ensure the paged stream request handler is registered using AddXHandler<TRequest, TResponse, THandler>() or the source generator.");

		if (handler is not Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>> typedHandler)
		{
			throw new InvalidOperationException(
				$"Invalid handler type for paged stream request '{requestType.FullName}'. Handler must be a paged stream request handler.");
		}

		return typedHandler(provider, request, cancellationToken);
	}
}

