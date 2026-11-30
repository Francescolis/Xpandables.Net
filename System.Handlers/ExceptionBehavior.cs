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
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace System.Handlers;

/// <summary>
/// A pipeline behavior that hands a failure of the void request pipeline to
/// <see cref="IRequestHandlerException{TRequest}"/>.
/// </summary>
/// <remarks>
/// <para>Every exception is routed to the handler except an <see cref="OperationCanceledException"/> raised while the
/// request's <see cref="CancellationToken"/> is cancelled: a cancelled request stays cancelled.</para>
/// <para>An exception thrown by the handler propagates unchanged. Without a handler, the original exception
/// propagates with its stack trace.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <param name="exceptionHandler">The exception handler; optional.</param>
public sealed class ExceptionBehavior<TRequest>(
	IRequestHandlerException<TRequest>? exceptionHandler = default) :
	IPipelineBehavior<TRequest>
	where TRequest : class, IRequest
{
	/// <inheritdoc/>
	public ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		// Without an exception handler there is nothing to recover to: the request is the next step's own call.
		return exceptionHandler is null ? nextHandler() : GuardAsync(exceptionHandler, request, nextHandler, cancellationToken);
	}

	private static async ValueTask GuardAsync(
		IRequestHandlerException<TRequest> exceptionHandler,
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken)
	{
		try
		{
			await nextHandler().ConfigureAwait(false);
		}
		catch (Exception exception)
			when (!ExceptionRecovery.IsCancellationOf(exception, cancellationToken))
		{
			ExceptionDispatchInfo failure = ExceptionDispatchInfo.Capture(exception);

			try
			{
				await exceptionHandler.HandleAsync(request, exception, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception rethrown) when (ReferenceEquals(rethrown, exception))
			{
				failure.Throw();
				throw;
			}
		}
	}
}

/// <summary>
/// A pipeline behavior that hands a failure of the request pipeline to
/// <see cref="IRequestHandlerException{TRequest, TResponse}"/>, whose result becomes the response.
/// </summary>
/// <remarks>
/// <para>Every exception is routed to the handler except an <see cref="OperationCanceledException"/> raised while the
/// request's <see cref="CancellationToken"/> is cancelled: a cancelled request stays cancelled.</para>
/// <para>An exception thrown by the handler propagates unchanged. Without a handler, the original exception
/// propagates with its stack trace.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="exceptionHandler">The exception handler; optional.</param>
public sealed class ExceptionBehavior<TRequest, TResponse>(
	IRequestHandlerException<TRequest, TResponse>? exceptionHandler = default) :
	IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	/// <inheritdoc/>
	public ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		// Without an exception handler there is nothing to recover to: the request is the next step's own call.
		return exceptionHandler is null ? nextHandler() : GuardAsync(exceptionHandler, request, nextHandler, cancellationToken);
	}

	private static async ValueTask<TResponse> GuardAsync(
		IRequestHandlerException<TRequest, TResponse> exceptionHandler,
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		try
		{
			return await nextHandler().ConfigureAwait(false);
		}
		catch (Exception exception)
			when (!ExceptionRecovery.IsCancellationOf(exception, cancellationToken))
		{
			return await ExceptionRecovery
				.RecoverAsync(request, ExceptionDispatchInfo.Capture(exception), exceptionHandler, cancellationToken)
				.ConfigureAwait(false);
		}
	}
}

/// <summary>
/// A pipeline behavior that replaces a failing stream request with the single item returned by
/// <see cref="IRequestHandlerException{TRequest, TResponse}"/>.
/// </summary>
/// <remarks>
/// <para>A failure of the handler call, of <c>GetAsyncEnumerator</c> or of any <c>MoveNextAsync</c> ends the stream
/// with the recovered item; the items already produced stay produced. An <see cref="OperationCanceledException"/>
/// raised while the enumeration is cancelled is never routed.</para>
/// <para>An exception thrown by the handler propagates unchanged. Without a handler, the behavior passes the stream
/// through untouched.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the streamed items.</typeparam>
/// <param name="exceptionHandler">The exception handler; optional.</param>
public sealed class StreamExceptionBehavior<TRequest, TResponse>(
	IRequestHandlerException<TRequest, TResponse>? exceptionHandler = default) :
	IStreamPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <inheritdoc/>
	public IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		// Without an exception handler there is nothing to recover to: the stream is the handler's, failures included.
		if (exceptionHandler is null)
		{
			return nextHandler();
		}

		IAsyncEnumerable<TResponse>? source = ExceptionRecovery.Call(() => nextHandler(), cancellationToken, out ExceptionDispatchInfo? failure);

		return ExceptionRecovery.GuardAsync(request, source, failure, exceptionHandler, cancellationToken);
	}
}

/// <summary>
/// A pipeline behavior that replaces a failing paged stream request with the single item returned by
/// <see cref="IRequestHandlerException{TRequest, TResponse}"/>.
/// </summary>
/// <remarks>
/// <para>A failure of the handler call, of <c>GetAsyncEnumerator</c> or of any <c>MoveNextAsync</c> ends the sequence
/// with the recovered item; the items already produced stay produced. An <see cref="OperationCanceledException"/>
/// raised while the enumeration is cancelled is never routed.</para>
/// <para>The pagination is the source's; when the handler call itself failed, or when the source's pagination fails
/// (with an exception that is not a cancellation of the request or of the pagination call), it describes the one
/// recovered item. After a failure in the middle of the enumeration, the pagination still describes the source.
/// Disposing the result disposes the source, once.</para>
/// <para>Without an exception handler, the behavior returns the handler's sequence untouched.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the streamed items.</typeparam>
/// <param name="exceptionHandler">The exception handler; optional.</param>
public sealed class PagedExceptionBehavior<TRequest, TResponse>(
	IRequestHandlerException<TRequest, TResponse>? exceptionHandler = default) :
	IStreamPagedPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <inheritdoc/>
	public IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamPagedRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		// Without an exception handler there is nothing to recover to: the sequence is the handler's, failures and
		// pagination included.
		if (exceptionHandler is null)
		{
			return nextHandler();
		}

		IAsyncPagedEnumerable<TResponse>? source = ExceptionRecovery.Call(() => nextHandler(), cancellationToken, out ExceptionDispatchInfo? failure);
		IAsyncEnumerable<TResponse> items = ExceptionRecovery.GuardAsync(request, source, failure, exceptionHandler, cancellationToken);

		return new SourceOwningPagedEnumerable<TResponse>(items, source, cancellationToken);
	}
}

/// <summary>
/// The recovery logic shared by the exception behaviors.
/// </summary>
internal static class ExceptionRecovery
{
	/// <summary>
	/// Returns whether <paramref name="exception"/> is the cancellation of the operation observing
	/// <paramref name="cancellationToken"/>, which is never handed to an exception handler.
	/// </summary>
	internal static bool IsCancellationOf(Exception exception, CancellationToken cancellationToken) =>
		exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

	/// <summary>Calls <paramref name="factory"/>, capturing a failure that is not a cancellation.</summary>
	internal static T? Call<T>(Func<T> factory, CancellationToken cancellationToken, out ExceptionDispatchInfo? failure)
		where T : class
	{
		try
		{
			failure = null;
			return factory();
		}
		catch (Exception exception) when (!IsCancellationOf(exception, cancellationToken))
		{
			failure = ExceptionDispatchInfo.Capture(exception);
			return null;
		}
	}

	/// <summary>Calls <paramref name="handler"/>, or rethrows <paramref name="failure"/> with its stack when there is none.</summary>
	internal static async ValueTask<TResponse> RecoverAsync<TRequest, TResponse>(
		TRequest request,
		ExceptionDispatchInfo failure,
		IRequestHandlerException<TRequest, TResponse>? handler,
		CancellationToken cancellationToken)
		where TRequest : class, IRequestBase
	{
		if (handler is null)
		{
			failure.Throw();
		}

		try
		{
			return await handler.HandleAsync(request, failure.SourceException, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception rethrown) when (ReferenceEquals(rethrown, failure.SourceException))
		{
			// "throw exception;" in the handler reset the original stack trace; restore it.
			failure.Throw();
			throw;
		}
	}

	/// <summary>
	/// Enumerates <paramref name="source"/>; a failure that is not a cancellation ends the sequence with the recovered item.
	/// </summary>
	internal static async IAsyncEnumerable<TResponse> GuardAsync<TRequest, TResponse>(
		TRequest request,
		IAsyncEnumerable<TResponse>? source,
		ExceptionDispatchInfo? failure,
		IRequestHandlerException<TRequest, TResponse>? handler,
		[EnumeratorCancellation] CancellationToken cancellationToken)
		where TRequest : class, IRequestBase
	{
		if (failure is null)
		{
			IAsyncEnumerator<TResponse>? enumerator = Call(() => source!.GetAsyncEnumerator(cancellationToken), cancellationToken, out failure);

			if (enumerator is not null)
			{
				await using (enumerator.ConfigureAwait(false))
				{
					while (true)
					{
						bool moved;

						try
						{
							moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
						}
						catch (Exception exception) when (!IsCancellationOf(exception, cancellationToken))
						{
							failure = ExceptionDispatchInfo.Capture(exception);
							break;
						}

						if (!moved)
						{
							break;
						}

						yield return enumerator.Current;
					}
				}
			}
		}

		if (failure is not null)
		{
			yield return await RecoverAsync(request, failure, handler, cancellationToken).ConfigureAwait(false);
		}
	}
}

/// <summary>
/// The paged result of <see cref="PagedExceptionBehavior{TRequest, TResponse}"/>: the guarded items, the source's
/// guarded pagination, and the source's disposal.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
internal sealed class SourceOwningPagedEnumerable<T> : IAsyncPagedEnumerable<T>
{
	private readonly IAsyncPagedEnumerable<T> _view;
	private readonly IAsyncPagedEnumerable<T>? _source;
	private readonly StrongBox<int> _disposed;

	/// <summary>Wraps <paramref name="items"/>; <paramref name="source"/> is null when the handler call failed.</summary>
	/// <param name="items">The guarded items.</param>
	/// <param name="source">The handler's sequence, or <see langword="null"/> when the handler call failed.</param>
	/// <param name="requestToken">The request's token: a cancellation it raised is never recovered.</param>
	internal SourceOwningPagedEnumerable(IAsyncEnumerable<T> items, IAsyncPagedEnumerable<T>? source, CancellationToken requestToken)
	{
		_view = AsyncPagedEnumerable.Create(items, PaginationOf(source, requestToken));
		_source = source;
		_disposed = new StrongBox<int>();
	}

	private SourceOwningPagedEnumerable(IAsyncPagedEnumerable<T> view, IAsyncPagedEnumerable<T>? source, StrongBox<int> disposed)
	{
		_view = view;
		_source = source;
		_disposed = disposed;
	}

	/// <inheritdoc />
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		_view.GetAsyncEnumerator(cancellationToken);

	/// <inheritdoc />
	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		_view.GetPaginationAsync(cancellationToken);

	/// <inheritdoc />
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new SourceOwningPagedEnumerable<T>(_view.WithStrategy(strategy), _source, _disposed);

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed.Value, 1) != 0)
		{
			return;
		}

		try
		{
			await _view.DisposeAsync().ConfigureAwait(false);
		}
		finally
		{
			if (_source is not null)
			{
				await _source.DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	// A failed handler call yields the one recovered item, so the pagination says exactly that. A failed source
	// pagination (the COUNT of a repository, which an HTTP writer asks before the first item) says the same: the
	// enumeration of a source that cannot paginate is expected to fail too and end with the recovered item.
	private static Func<CancellationToken, ValueTask<Pagination>> PaginationOf(IAsyncPagedEnumerable<T>? source, CancellationToken requestToken) =>
		source is null
			? static _ => ValueTask.FromResult(Recovered)
			: cancellationToken => GuardPaginationAsync(source, requestToken, cancellationToken);

	private static Pagination Recovered => Pagination.FromTotalCount(1);

	private static async ValueTask<Pagination> GuardPaginationAsync(
		IAsyncPagedEnumerable<T> source,
		CancellationToken requestToken,
		CancellationToken cancellationToken)
	{
		try
		{
			return await source.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
			when (!ExceptionRecovery.IsCancellationOf(exception, requestToken)
				&& !ExceptionRecovery.IsCancellationOf(exception, cancellationToken))
		{
			return Recovered;
		}
	}
}
