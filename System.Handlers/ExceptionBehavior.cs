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
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a void request.
/// </summary>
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
            when (exception is not ArgumentNullException)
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
                    when (ex is not ArgumentNullException)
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
            when (exception is not ArgumentNullException)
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
                    when (ex is not ArgumentNullException)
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

        return Impl();

        async IAsyncEnumerable<TResponse> Impl()
        {
            IAsyncEnumerable<TResponse> source = null!;
            Exception? factoryException = null;
            try
            {
                source = nextHandler();
            }
            catch (Exception exception) when (exception is not ArgumentNullException)
            {
                factoryException = exception;
            }

            if (factoryException is not null)
            {
                TResponse recovered = await RecoverAsync(request, factoryException, cancellationToken).ConfigureAwait(false);
                yield return recovered;
                yield break;
            }

            IAsyncEnumerator<TResponse> enumerator = source.GetAsyncEnumerator(cancellationToken);
            await using (enumerator.ConfigureAwait(false))
            {
                while (true)
                {
                    bool hasNext = false;
                    Exception? moveNextException = null;
                    try
                    {
                        hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not ArgumentNullException)
                    {
                        moveNextException = exception;
                    }

                    if (moveNextException is not null)
                    {
                        TResponse recovered = await RecoverAsync(request, moveNextException, cancellationToken).ConfigureAwait(false);
                        yield return recovered;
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

    private async ValueTask<TResponse> RecoverAsync(
        TRequest request,
        Exception exception,
        CancellationToken cancellationToken)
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
                when (ex is not ArgumentNullException)
            {
                throw new AggregateException(
                    "An error occurred while handling the exception.",
                    ex,
                    exception);
            }
        }

        throw exception;
    }
}

/// <summary>
/// A pipeline decorator that handles exceptions thrown during the execution
/// of a paged stream request.
/// </summary>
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

        IAsyncPagedEnumerable<TResponse>? source = null;
        Exception? factoryException = null;
        try
        {
            source = nextHandler();
        }
        catch (Exception exception) when (exception is not ArgumentNullException)
        {
            factoryException = exception;
        }

        return AsyncPagedEnumerable.Create(Impl(), PaginationAsync);

        // A failed factory yields the one recovered item, so the pagination says exactly that.
        ValueTask<Pagination> PaginationAsync(CancellationToken ct) =>
            source is null
                ? ValueTask.FromResult(Pagination.FromTotalCount(1))
                : new ValueTask<Pagination>(source.GetPaginationAsync(ct));

        async IAsyncEnumerable<TResponse> Impl()
        {
            if (factoryException is not null)
            {
                TResponse recovered = await RecoverAsync(request, factoryException, cancellationToken).ConfigureAwait(false);
                yield return recovered;
                yield break;
            }

            IAsyncEnumerator<TResponse> enumerator = source!.GetAsyncEnumerator(cancellationToken);
            await using (enumerator.ConfigureAwait(false))
            {
                while (true)
                {
                    bool hasNext = false;
                    Exception? moveNextException = null;
                    try
                    {
                        hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not ArgumentNullException)
                    {
                        moveNextException = exception;
                    }

                    if (moveNextException is not null)
                    {
                        TResponse recovered = await RecoverAsync(request, moveNextException, cancellationToken).ConfigureAwait(false);
                        yield return recovered;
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

    private async ValueTask<TResponse> RecoverAsync(
        TRequest request,
        Exception exception,
        CancellationToken cancellationToken)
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
                when (ex is not ArgumentNullException)
            {
                throw new AggregateException(
                    "An error occurred while handling the exception.",
                    ex,
                    exception);
            }
        }

        throw exception;
    }
}
