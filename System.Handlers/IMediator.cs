namespace System.Handlers;

/// <summary>
/// Defines a contract for sending requests to handlers and receiving execution results asynchronously.
/// </summary>
public interface IMediator
{
	/// <summary>
	/// Sends a void request asynchronously.
	/// </summary>
	ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest;

	/// <summary>
	/// Sends a request asynchronously and returns the response. Both type parameters are specified explicitly.
	/// </summary>
	ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse>;

	/// <summary>
	/// Sends a request asynchronously and returns the response with only <typeparamref name="TResponse"/> specified.
	/// </summary>
	ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Creates an asynchronous stream from a stream request with both type parameters specified explicitly.
	/// </summary>
	Collections.Generic.IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse>;

	/// <summary>
	/// Creates an asynchronous stream from a stream request with only <typeparamref name="TResponse"/> specified.
	/// </summary>
	Collections.Generic.IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default);

	/// <summary>
	/// Creates an asynchronous paged stream from a paged stream request with both type parameters specified explicitly.
	/// </summary>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse>;

	/// <summary>
	/// Creates an asynchronous paged stream from a paged stream request with only <typeparamref name="TResponse"/> specified.
	/// </summary>
	Collections.Generic.IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default);
}
