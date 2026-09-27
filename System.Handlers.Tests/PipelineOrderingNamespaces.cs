namespace System.Handlers.Tests.NsA
{
	public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
		where TRequest : class, IRequest<TResponse>
	{
		public async ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) =>
			(TResponse)(object)(await next() + "|A");
	}
}

namespace System.Handlers.Tests.NsB
{
	public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
		where TRequest : class, IRequest<TResponse>
	{
		public async ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) =>
			(TResponse)(object)(await next() + "|B");
	}
}
