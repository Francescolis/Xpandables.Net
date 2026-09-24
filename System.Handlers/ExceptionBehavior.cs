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

namespace System.Handlers;

/// <summary>
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a void request.
/// </summary>
/// <remarks>The caller's own cancellation is never handed to the exception handler; it propagates as is.</remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <param name="exceptionHandler">The optional exception handler.</param>
public sealed class ExceptionBehavior<TRequest>(
    IRequestHandlerException<TRequest>? exceptionHandler = default) :
    IPipelineBehavior<TRequest>
    where TRequest : class, IRequest
{
    /// <inheritdoc/>
    public async ValueTask HandleAsync(
        TRequest request,
        RequestHandler nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        try
        {
            await nextHandler().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is not ArgumentNullException
                && !PipelineCancellation.IsRequestedBy(exception, cancellationToken))
        {
            if (exceptionHandler is not null)
            {
                try
                {
                    await exceptionHandler
                        .HandleAsync(request, exception, cancellationToken)
                        .ConfigureAwait(false);

                    return;
                }
                catch (Exception ex)
                    when (ex is not ArgumentNullException
                        && !PipelineCancellation.IsRequestedBy(ex, cancellationToken))
                {
                    AggregateException aggregateException = new(
                        "An error occurred while handling the exception.",
                        ex,
                        exception);

                    throw aggregateException;
                }
            }

            throw;
        }
    }
}

/// <summary>
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a request.
/// </summary>
/// <remarks>The caller's own cancellation is never handed to the exception handler; it propagates as is.</remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the response.</typeparam>
/// <param name="exceptionHandler">The optional exception handler.</param>
public sealed class ExceptionBehavior<TRequest, TResponse>(
    IRequestHandlerException<TRequest, TResponse>? exceptionHandler = default) :
    IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    /// <inheritdoc/>
    public async ValueTask<TResponse> HandleAsync(
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        try
        {
            return await nextHandler().ConfigureAwait(false);
        }
        catch (Exception exception)
            when (exception is not ArgumentNullException
                && !PipelineCancellation.IsRequestedBy(exception, cancellationToken))
        {
            if (exceptionHandler is not null)
            {
                try
                {
                    return await exceptionHandler
                        .HandleAsync(request, exception, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                    when (ex is not ArgumentNullException
                        && !PipelineCancellation.IsRequestedBy(ex, cancellationToken))
                {
                    AggregateException aggregateException = new(
                        "An error occurred while handling the exception.",
                        ex,
                        exception);

                    throw aggregateException;
                }
            }

            throw;
        }
    }
}

/// <summary>
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a stream request.
/// </summary>
/// <remarks>
/// <para>Without an exception handler the behavior has nothing to do and returns the inner sequence
/// unchanged: a failure surfaces where it happens, with its own stack trace.</para>
/// <para>With a handler, a failure — while resolving the sequence or while enumerating it — ends the
/// stream with the item the handler returns. The handler's sequence is enumerated with both the
/// dispatch token and the consumer's token (<c>WithCancellation</c>), and a cancellation requested by
/// either is never handed to the handler.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
/// <param name="exceptionHandler">The optional exception handler.</param>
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

        return exceptionHandler is null
            ? nextHandler()
            : RecoverAsync(exceptionHandler, request, nextHandler, cancellationToken);
    }

    private static async IAsyncEnumerable<TResponse> RecoverAsync(
        IRequestHandlerException<TRequest, TResponse> handler,
        TRequest request,
        StreamRequestHandler<TResponse> nextHandler,
        CancellationToken dispatchToken,
        [EnumeratorCancellation] CancellationToken enumerationToken = default)
    {
        using CancellationTokenSource? linked =
            PipelineCancellation.Link(dispatchToken, enumerationToken, out CancellationToken token);

        IAsyncEnumerable<TResponse>? source = null;
        Exception? failure = null;
        try
        {
            source = nextHandler();
        }
        catch (Exception exception)
            when (exception is not ArgumentNullException && !PipelineCancellation.IsRequestedBy(exception, token))
        {
            failure = exception;
        }

        if (failure is not null)
        {
            yield return await ExceptionRecovery.RecoverAsync(handler, request, failure, token).ConfigureAwait(false);
            yield break;
        }

        IAsyncEnumerator<TResponse> enumerator = source!.GetAsyncEnumerator(token);
        await using (enumerator.ConfigureAwait(false))
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                    when (exception is not ArgumentNullException && !PipelineCancellation.IsRequestedBy(exception, token))
                {
                    failure = exception;
                    hasNext = false;
                }

                if (failure is not null)
                {
                    yield return await ExceptionRecovery.RecoverAsync(handler, request, failure, token).ConfigureAwait(false);
                    yield break;
                }

                if (!hasNext)
                {
                    yield break;
                }

                yield return enumerator.Current;
            }
        }
    }
}

/// <summary>
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a paged stream request.
/// </summary>
/// <remarks>
/// <para>Without an exception handler the behavior has nothing to do and returns the inner sequence
/// unchanged: a failure surfaces where it happens, with its own stack trace, and disposing the result
/// disposes the handler's sequence.</para>
/// <para>With a handler, a failure — while resolving the sequence or while enumerating it — ends the
/// sequence with the item the handler returns. The pagination is the inner sequence's own; a failure to
/// resolve the sequence reports the single recovered item. The inner sequence is enumerated with both
/// the dispatch token and the consumer's token, a cancellation requested by either is never handed to
/// the handler, and disposing the result disposes the inner sequence.</para>
/// </remarks>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
/// <param name="exceptionHandler">The optional exception handler.</param>
public sealed class PagedExceptionBehavior<TRequest, TResponse>(
    IRequestHandlerException<TRequest, TResponse>? exceptionHandler = default) :
    IStreamPagedPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IStreamPagedRequest<TResponse>
{
    /// <inheritdoc/>
    /// <remarks>
    /// The inner sequence is resolved here, not at enumeration, and its pagination is forwarded as
    /// is. Wrapping the stream without a pagination factory made the wrapper fall back to counting
    /// what it enumerated: a page of 20 out of 200 came back as <c>TotalCount = 20</c>,
    /// <c>HasNextPage = false</c>, and every consumer trusting the metadata stopped after the first
    /// page — while the repository's own COUNT never ran. Resolving eagerly matches the rest of the
    /// pipeline (the mediator builds it under the request scope; the authorization behavior calls
    /// the next handler inline); a factory failure is still recovered at enumeration, as before.
    /// </remarks>
    public IAsyncPagedEnumerable<TResponse> HandleAsync(
        TRequest request,
        StreamPagedRequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        if (exceptionHandler is null)
        {
            return nextHandler();
        }

        IAsyncPagedEnumerable<TResponse>? source = null;
        Exception? factoryFailure = null;
        try
        {
            source = nextHandler();
        }
        catch (Exception exception)
            when (exception is not ArgumentNullException
                && !PipelineCancellation.IsRequestedBy(exception, cancellationToken))
        {
            factoryFailure = exception;
        }

        IAsyncPagedEnumerable<TResponse> recovering = AsyncPagedEnumerable.Create(
            RecoverAsync(exceptionHandler, request, source, factoryFailure, cancellationToken),
            PaginationAsync);

        return source is null ? recovering : new SourceOwningPagedEnumerable(recovering, source);

        // A failed factory yields the one recovered item, so the pagination says exactly that.
        ValueTask<Pagination> PaginationAsync(CancellationToken ct) =>
            source is null
                ? ValueTask.FromResult(Pagination.FromTotalCount(1))
                : new ValueTask<Pagination>(source.GetPaginationAsync(ct));
    }

    private static async IAsyncEnumerable<TResponse> RecoverAsync(
        IRequestHandlerException<TRequest, TResponse> handler,
        TRequest request,
        IAsyncPagedEnumerable<TResponse>? source,
        Exception? factoryFailure,
        CancellationToken dispatchToken,
        [EnumeratorCancellation] CancellationToken enumerationToken = default)
    {
        using CancellationTokenSource? linked =
            PipelineCancellation.Link(dispatchToken, enumerationToken, out CancellationToken token);

        if (factoryFailure is not null)
        {
            yield return await ExceptionRecovery.RecoverAsync(handler, request, factoryFailure, token).ConfigureAwait(false);
            yield break;
        }

        IAsyncEnumerator<TResponse> enumerator = source!.GetAsyncEnumerator(token);
        await using (enumerator.ConfigureAwait(false))
        {
            while (true)
            {
                bool hasNext;
                Exception? failure = null;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                    when (exception is not ArgumentNullException && !PipelineCancellation.IsRequestedBy(exception, token))
                {
                    failure = exception;
                    hasNext = false;
                }

                if (failure is not null)
                {
                    yield return await ExceptionRecovery.RecoverAsync(handler, request, failure, token).ConfigureAwait(false);
                    yield break;
                }

                if (!hasNext)
                {
                    yield break;
                }

                yield return enumerator.Current;
            }
        }
    }

    /// <summary>
    /// The recovering view of a paged sequence, which also owns that sequence: disposing the view
    /// disposes it, so the resources it holds (a response body, a connection) are released.
    /// </summary>
    private sealed class SourceOwningPagedEnumerable(
        IAsyncPagedEnumerable<TResponse> view,
        IAsyncPagedEnumerable<TResponse> source) : IAsyncPagedEnumerable<TResponse>
    {
        private int _disposed;

        public IAsyncPagedEnumerator<TResponse> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            view.GetAsyncEnumerator(cancellationToken);

        public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
            view.GetPaginationAsync(cancellationToken);

        public IAsyncPagedEnumerable<TResponse> WithStrategy(PaginationStrategy strategy) =>
            new SourceOwningPagedEnumerable(view.WithStrategy(strategy), source);

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await view.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await source.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// Recovery shared by the stream and paged exception behaviors.
/// </summary>
internal static class ExceptionRecovery
{
    /// <summary>
    /// Returns the item <paramref name="handler"/> produces for <paramref name="failure"/>.
    /// </summary>
    /// <remarks>A failure of the handler itself is reported together with the original failure. The
    /// caller's own cancellation propagates as is.</remarks>
    internal static async ValueTask<TResponse> RecoverAsync<TRequest, TResponse>(
        IRequestHandlerException<TRequest, TResponse> handler,
        TRequest request,
        Exception failure,
        CancellationToken cancellationToken)
        where TRequest : class, IRequestBase
    {
        try
        {
            return await handler
                .HandleAsync(request, failure, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
            when (ex is not ArgumentNullException && !PipelineCancellation.IsRequestedBy(ex, cancellationToken))
        {
            throw new AggregateException(
                "An error occurred while handling the exception.",
                ex,
                failure);
        }
    }
}
