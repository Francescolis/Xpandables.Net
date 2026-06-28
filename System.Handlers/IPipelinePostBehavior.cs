namespace System.Handlers;

/// <summary>
/// Defines a handler for post-processing a void request after the primary request handler has executed.
/// </summary>
/// <typeparam name="TRequest">The type of request to handle.</typeparam>
public interface IPipelinePostBehavior<TRequest>
    where TRequest : class, IRequest
{
    /// <summary>
    /// Asynchronously processes the request after handler execution.
    /// </summary>
    /// <param name="request">The request to handle.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    ValueTask HandleAsync(
        TRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for post-processing a request and its response after the primary request handler has executed.
/// </summary>
/// <typeparam name="TRequest">The type of request to handle.</typeparam>
/// <typeparam name="TResponse">The type of response returned by the request.</typeparam>
public interface IPipelinePostBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    /// <summary>
    /// Asynchronously processes the request and response.
    /// </summary>
    /// <param name="request">The request to handle.</param>
    /// <param name="response">The response to handle.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the processed response.</returns>
    ValueTask<TResponse> HandleAsync(
        TRequest request,
        TResponse response,
        CancellationToken cancellationToken = default);
}
