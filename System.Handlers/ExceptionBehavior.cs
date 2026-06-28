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
