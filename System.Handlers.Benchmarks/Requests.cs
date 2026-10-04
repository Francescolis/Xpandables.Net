using System.Runtime.CompilerServices;

namespace System.Handlers.Benchmarks;

/// <summary>The response every request returns: one cached instance, so no benchmark measures its allocation.</summary>
public sealed record Order(int Id, decimal Amount)
{
	public static readonly Order Sample = new(1, 12.5m);
}

public sealed record GetOrder(int Id) : IRequest<Order>;

public sealed record GetGuardedOrder(int Id) : IRequest<Order>;

public sealed record GetAuditedOrder(int Id) : IRequest<Order>;

public sealed record TouchOrder(int Id) : IRequest;

public sealed record ListOrders(int Count) : IStreamRequest<Order>;

public sealed record PageOrders(int Count) : IStreamPagedRequest<Order>;

/// <summary>Handlers that complete synchronously: the benchmarks measure the dispatch, not the work.</summary>
public sealed class OrderHandler<TRequest> : IRequestHandler<TRequest, Order>
	where TRequest : class, IRequest<Order>
{
	public ValueTask<Order> HandleAsync(TRequest request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(Order.Sample);
}

public sealed class TouchOrderHandler : IRequestHandler<TouchOrder>
{
	public ValueTask HandleAsync(TouchOrder request, CancellationToken cancellationToken = default) => default;
}

public sealed class ListOrdersHandler : IStreamRequestHandler<ListOrders, Order>
{
	public IAsyncEnumerable<Order> HandleAsync(ListOrders request, CancellationToken cancellationToken = default) =>
		Orders(request.Count, cancellationToken);

	internal static async IAsyncEnumerable<Order> Orders(int count, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; i < count; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			yield return Order.Sample;
		}

		await Task.CompletedTask.ConfigureAwait(false);
	}
}

public sealed class PageOrdersHandler : IStreamPagedRequestHandler<PageOrders, Order>
{
	public IAsyncPagedEnumerable<Order> HandleAsync(PageOrders request, CancellationToken cancellationToken = default) =>
		ListOrdersHandler.Orders(request.Count, cancellationToken).ToAsyncPagedEnumerable(request.Count);
}

/// <summary>Pass-through behaviors: three types, since a behavior type is registered once per request.</summary>
public sealed class FirstBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public ValueTask<TResponse> HandleAsync(TRequest context, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class SecondBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public ValueTask<TResponse> HandleAsync(TRequest context, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class ThirdBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public ValueTask<TResponse> HandleAsync(TRequest context, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class FirstVoidBehavior<TRequest> : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest
{
	public ValueTask HandleAsync(TRequest context, RequestHandler nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class SecondVoidBehavior<TRequest> : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest
{
	public ValueTask HandleAsync(TRequest context, RequestHandler nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class ThirdVoidBehavior<TRequest> : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest
{
	public ValueTask HandleAsync(TRequest context, RequestHandler nextHandler, CancellationToken cancellationToken) =>
		nextHandler();
}

public sealed class AuditPreBehavior : IPipelinePreBehavior<GetAuditedOrder>
{
	public ValueTask HandleAsync(GetAuditedOrder request, CancellationToken cancellationToken) => default;
}

public sealed class MaskPostBehavior : IPipelinePostBehavior<GetAuditedOrder, Order>
{
	public ValueTask<Order> HandleAsync(GetAuditedOrder request, Order response, CancellationToken cancellationToken) =>
		ValueTask.FromResult(response);
}
