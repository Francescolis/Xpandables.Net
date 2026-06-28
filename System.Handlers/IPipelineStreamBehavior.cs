namespace System.Handlers;

/// <summary>
/// Defines a contract for decorating a stream pipeline that produces <see cref="Collections.Generic.IAsyncEnumerable{T}"/>.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
public interface IStreamPipelineBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>
{
	/// <summary>
	/// Handles the pipeline request and invokes the next handler in the pipeline.
	/// </summary>
	/// <param name="context">The request context to process with.</param>
	/// <param name="nextHandler">The next handler factory in the pipeline.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>An async-enumerable sequence of <typeparamref name="TResponse"/> items.</returns>
	Collections.Generic.IAsyncEnumerable<TResponse> HandleAsync(
		TRequest context,
		Func<Collections.Generic.IAsyncEnumerable<TResponse>> nextHandler,
		CancellationToken cancellationToken);
}

/// <summary>
/// Defines a contract for decorating a paged stream pipeline that produces <see cref="Collections.Generic.IAsyncPagedEnumerable{T}"/>.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IStreamPagedRequest{TResponse}"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
public interface IStreamPagedPipelineBehavior<in TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>
{
	/// <summary>
	/// Handles the pipeline request and invokes the next handler in the pipeline.
	/// </summary>
	/// <param name="context">The request context to process with.</param>
	/// <param name="nextHandler">The next handler factory in the pipeline.</param>
	/// <param name="cancellationToken">A token to observe for cancellation requests.</param>
	/// <returns>An async-paged-enumerable sequence of <typeparamref name="TResponse"/> items.</returns>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest context,
		Func<Collections.Generic.IAsyncPagedEnumerable<TResponse>> nextHandler,
		CancellationToken cancellationToken);
}
