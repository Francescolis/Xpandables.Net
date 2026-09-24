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


using System.ComponentModel;

namespace System.Handlers;

/// <summary>
/// The dispatch paths of the mediator: each one runs the request pipeline with the ambient request scope that
/// <see cref="RequestScopeAccessor"/> exposes, for as long as the pipeline — or the stream it returns — runs.
/// </summary>
/// <remarks>
/// The built-in <see cref="IMediator"/> and the mediator emitted by the Xpandables source generator both call
/// these methods, so the two cannot diverge on scoping. Application code sends requests through
/// <see cref="IMediator"/>.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class MediatorDispatch
{
	/// <summary>Sends a void request through its pipeline.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>A task that completes when the pipeline has run.</returns>
	public static async ValueTask SendAsync<TRequest>(IServiceProvider provider, TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IRequest
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(request);

		// The scope must remain ambient for the whole pipeline, not just until the ValueTask is
		// handed back, so this method awaits rather than returning the task directly.
		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		await RequestPipelineCache<TRequest>
			.HandlerAsync(provider, request, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>Sends a request through its pipeline and returns the response.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The response.</returns>
	public static async ValueTask<TResponse> SendAsync<TRequest, TResponse>(IServiceProvider provider, TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		return await RequestPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>Sends a request whose type is known only at run time, through the handler registered for it.</summary>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="requestProvider">The registered handlers, by request type.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The response.</returns>
	/// <exception cref="InvalidOperationException">No handler is registered for the request type.</exception>
	public static async ValueTask<TResponse> SendAsync<TResponse>(
		IServiceProvider provider,
		IRequestProvider requestProvider,
		IRequest<TResponse> request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(requestProvider);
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

		return await typedHandler(provider, request, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>Creates the stream of a stream request.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The stream; the pipeline runs as it is enumerated.</returns>
	public static IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(IServiceProvider provider, TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(request);

		// A stream is consumed after this method returns, so the scope is re-established around each
		// step of the enumeration rather than around this call.
		return ScopedAsyncEnumerable.Create(
			provider,
			() => StreamPipelineCache<TRequest, TResponse>.HandlerAsync(provider, request, cancellationToken),
			cancellationToken);
	}

	/// <summary>Creates the stream of a stream request whose type is known only at run time.</summary>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="requestProvider">The registered handlers, by request type.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The stream; the handler is looked up and the pipeline runs as it is enumerated.</returns>
	public static IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(
		IServiceProvider provider,
		IRequestProvider requestProvider,
		IStreamRequest<TResponse> request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(requestProvider);
		ArgumentNullException.ThrowIfNull(request);

		return ScopedAsyncEnumerable.Create(
			provider,
			() =>
			{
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
			},
			cancellationToken);
	}

	/// <summary>Creates the paged stream of a paged stream request.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The paged stream.</returns>
	public static IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(IServiceProvider provider, TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(request);

		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);

		// The pipeline is built eagerly under the scope; the wrapper re-establishes it for the
		// deferred enumeration and pagination calls that happen after this method returns.
		IAsyncPagedEnumerable<TResponse> paged = StreamPagedPipelineCache<TRequest, TResponse>
			.HandlerAsync(provider, request, cancellationToken);

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, paged);
	}

	/// <summary>Creates the paged stream of a paged stream request whose type is known only at run time.</summary>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="provider">The service provider of the current scope.</param>
	/// <param name="requestProvider">The registered handlers, by request type.</param>
	/// <param name="request">The request.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The paged stream.</returns>
	/// <exception cref="InvalidOperationException">No handler is registered for the request type.</exception>
	public static IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(
		IServiceProvider provider,
		IRequestProvider requestProvider,
		IStreamPagedRequest<TResponse> request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(requestProvider);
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

		IAsyncPagedEnumerable<TResponse> paged = typedHandler(provider, request, cancellationToken);

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, paged);
	}
}
