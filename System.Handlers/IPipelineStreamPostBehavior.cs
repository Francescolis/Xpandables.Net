namespace System.Handlers;

/// <summary>
/// Defines a handler for post-processing a stream request and its async-enumerable response.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
public interface IStreamPipelinePostBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <summary>
	/// Processes the request and the async-enumerable response after handler execution.
	/// </summary>
	/// <param name="request">The request that was processed.</param>
	/// <param name="response">The async-enumerable response from the handler.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>A potentially wrapped async-enumerable sequence.</returns>
	Collections.Generic.IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		Collections.Generic.IAsyncEnumerable<TResponse> response,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// Defines a handler for post-processing a paged stream request and its async-paged-enumerable response.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
public interface IStreamPagedPipelinePostBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <summary>
	/// Processes the request and the async-paged-enumerable response after handler execution.
	/// </summary>
	/// <param name="request">The request that was processed.</param>
	/// <param name="response">The async-paged-enumerable response from the handler.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>A potentially wrapped async-paged-enumerable sequence.</returns>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest request,
		Collections.Generic.IAsyncPagedEnumerable<TResponse> response,
		CancellationToken cancellationToken = default);
}
