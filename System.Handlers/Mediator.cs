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
using System.Runtime.ExceptionServices;

namespace System.Handlers;

/// <summary>
/// Dispatches requests to their pipelines, with the mediator's provider as the ambient request scope when
/// <see cref="HandlerOptions.FlowRequestScope"/> asks for it and it is not ambient already.
/// </summary>
/// <remarks>
/// <para>The scope is entered with one <see cref="AsyncLocal{T}"/> write inside an async method: the method restores
/// the caller's execution context when it returns synchronously, which ends the scope; a pipeline that completes
/// asynchronously restores it before completing the task. With nothing to enter, a request goes straight to its
/// pipeline, and one with no behavior to its handler, with no state machine.</para>
/// <para>Every failure of a request, the container's included, is reported through the returned task.</para>
/// </remarks>
internal sealed class Mediator(IServiceProvider provider, IRequestProvider requestProvider, PipelineShapes shapes) : IMediator
{
	private bool EntersScope =>
		shapes.Options.FlowRequestScope && !ReferenceEquals(RequestScopeAccessor.Current, provider);

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Not handled: reported through the returned task, as an async method does.")]
	public ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest
	{
		if (request is null)
		{
			return ValueTask.FromException(new ArgumentNullException(nameof(request)));
		}

		if (EntersScope)
		{
			return SendInScopeAsync(request, cancellationToken);
		}

		try
		{
			return RequestPipelineCache<TRequest>.SendAsync(provider, shapes, request, cancellationToken);
		}
		catch (Exception exception)
		{
			return FaultedAsync(exception);
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Not handled: reported through the returned task, as an async method does.")]
	public ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>
	{
		if (request is null)
		{
			return ValueTask.FromException<TResponse>(new ArgumentNullException(nameof(request)));
		}

		if (EntersScope)
		{
			return SendInScopeAsync<TRequest, TResponse>(request, cancellationToken);
		}

		try
		{
			return RequestPipelineCache<TRequest, TResponse>.SendAsync(provider, shapes, request, cancellationToken);
		}
		catch (Exception exception)
		{
			return FaultedAsync<TResponse>(exception);
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Not handled: reported through the returned task, as an async method does.")]
	public ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		if (request is null)
		{
			return ValueTask.FromException<TResponse>(new ArgumentNullException(nameof(request)));
		}

		try
		{
			Type requestType = request.GetType();
			if (!requestProvider.TryGetHandler(requestType, out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>? handler))
			{
				return ValueTask.FromException<TResponse>(new InvalidOperationException(
					$"No handler registered for request type '{requestType.FullName}' returning '{typeof(TResponse).FullName}'. " +
					"Ensure the request handler is registered using AddXRequestHandler<TRequest, TResponse, THandler>() or the source generator."));
			}

			return EntersScope
				? SendInScopeAsync(handler, request, cancellationToken)
				: handler(provider, request, cancellationToken);
		}
		catch (Exception exception)
		{
			return FaultedAsync<TResponse>(exception);
		}
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		if (!shapes.Options.FlowRequestScope)
		{
			return StreamPipelineCache<TRequest, TResponse>.Create(provider, shapes, request, cancellationToken);
		}

		// The pipeline is built at the call, so a missing handler fails here; a stream is consumed after this method
		// returns, so the wrapper re-establishes the scope around each step of the enumeration.
		using IDisposable? scope = PipelineServices.EnterScope(provider);

		IAsyncEnumerable<TResponse> stream = StreamPipelineCache<TRequest, TResponse>
			.Create(provider, shapes, request, cancellationToken);

		return new ScopedAsyncEnumerable<TResponse>(provider, stream, cancellationToken);
	}

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		Type requestType = request.GetType();
		if (!requestProvider.TryGetStreamHandler(requestType, out Func<IServiceProvider, IStreamRequest<TResponse>, CancellationToken, IAsyncEnumerable<TResponse>>? handler))
		{
			throw new InvalidOperationException(
				$"No stream handler registered for request type '{requestType.FullName}' streaming '{typeof(TResponse).FullName}'. " +
				"Ensure the stream request handler is registered using AddXStreamRequestHandler<TRequest, TResponse, THandler>() or the source generator.");
		}

		if (!shapes.Options.FlowRequestScope)
		{
			return handler(provider, request, cancellationToken);
		}

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		return new ScopedAsyncEnumerable<TResponse>(provider, handler(provider, request, cancellationToken), cancellationToken);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "The paged sequence is handed to the caller, inside the wrapper that disposes it.")]
	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse>
	{
		ArgumentNullException.ThrowIfNull(request);

		if (!shapes.Options.FlowRequestScope)
		{
			return StreamPagedPipelineCache<TRequest, TResponse>.Create(provider, shapes, request, cancellationToken);
		}

		// The pipeline is built eagerly under the scope; the wrapper re-establishes it for the
		// deferred enumeration and pagination calls that happen after this method returns.
		using IDisposable? scope = PipelineServices.EnterScope(provider);

		IAsyncPagedEnumerable<TResponse> paged = StreamPagedPipelineCache<TRequest, TResponse>
			.Create(provider, shapes, request, cancellationToken);

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, paged);
	}

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		Type requestType = request.GetType();
		if (!requestProvider.TryGetStreamPagedHandler(requestType, out Func<IServiceProvider, IStreamPagedRequest<TResponse>, CancellationToken, IAsyncPagedEnumerable<TResponse>>? handler))
		{
			throw new InvalidOperationException(
				$"No paged stream handler registered for request type '{requestType.FullName}' streaming '{typeof(TResponse).FullName}'. " +
				"Ensure the paged stream request handler is registered using AddXStreamPagedRequestHandler<TRequest, TResponse, THandler>() or the source generator.");
		}

		if (!shapes.Options.FlowRequestScope)
		{
			return handler(provider, request, cancellationToken);
		}

		using IDisposable? scope = PipelineServices.EnterScope(provider);

		return new ScopedAsyncPagedEnumerable<TResponse>(provider, handler(provider, request, cancellationToken));
	}

	// One write enters the scope. The method's return ends it when the pipeline completes synchronously (the method
	// builder restores the caller's context); otherwise a second write restores the previous value before the task
	// completes, so a continuation that does not flow the execution context does not run in it.
	private async ValueTask SendInScopeAsync<TRequest>(TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IRequest
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask pending = RequestPipelineCache<TRequest>.SendAsync(provider, shapes, request, cancellationToken);
		if (pending.IsCompletedSuccessfully)
		{
			return;
		}

		try
		{
			await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	private async ValueTask<TResponse> SendInScopeAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken)
		where TRequest : class, IRequest<TResponse>
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask<TResponse> pending = RequestPipelineCache<TRequest, TResponse>.SendAsync(provider, shapes, request, cancellationToken);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		try
		{
			return await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	private async ValueTask<TResponse> SendInScopeAsync<TResponse>(
		Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>> handler,
		IRequest<TResponse> request,
		CancellationToken cancellationToken)
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask<TResponse> pending = handler(provider, request, cancellationToken);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		try
		{
			return await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	// A failure raised before the pipeline returned its task, reported through a task as an async method does (a
	// cancellation makes it a cancelled task).
	private static async ValueTask FaultedAsync(Exception exception)
	{
		await Task.CompletedTask.ConfigureAwait(false);
		ExceptionDispatchInfo.Throw(exception);
	}

	private static async ValueTask<TResponse> FaultedAsync<TResponse>(Exception exception)
	{
		await Task.CompletedTask.ConfigureAwait(false);
		ExceptionDispatchInfo.Throw(exception);
		return default!;
	}
}
