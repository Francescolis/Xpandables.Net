using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Benchmarks;

/// <summary>The application's registrations, with <c>behaviors</c> pass-through behaviors on <see cref="GetOrder"/> and
/// <see cref="TouchOrder"/>.</summary>
internal static class Container
{
	public static ServiceProvider Build(int behaviors = 0)
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<GetOrder, Order, OrderHandler<GetOrder>>();
		services.AddXRequestHandler<GetGuardedOrder, Order, OrderHandler<GetGuardedOrder>>();
		services.AddXRequestHandler<GetAuditedOrder, Order, OrderHandler<GetAuditedOrder>>();
		services.AddXRequestHandler<TouchOrder, TouchOrderHandler>();
		services.AddXStreamRequestHandler<ListOrders, Order, ListOrdersHandler>();
		services.AddXStreamPagedRequestHandler<PageOrders, Order, PageOrdersHandler>();

		services.AddXExceptionBehavior<GetGuardedOrder, Order>();
		services.AddXPipelinePreBehavior<GetAuditedOrder, AuditPreBehavior>();
		services.AddXPipelinePostBehavior<GetAuditedOrder, Order, MaskPostBehavior>();

		if (behaviors >= 1)
		{
			services.AddXPipelineBehavior<GetOrder, Order, FirstBehavior<GetOrder, Order>>();
			services.AddXPipelineBehavior<TouchOrder, FirstVoidBehavior<TouchOrder>>();
		}

		if (behaviors >= 2)
		{
			services.AddXPipelineBehavior<GetOrder, Order, SecondBehavior<GetOrder, Order>>();
			services.AddXPipelineBehavior<TouchOrder, SecondVoidBehavior<TouchOrder>>();
		}

		if (behaviors >= 3)
		{
			services.AddXPipelineBehavior<GetOrder, Order, ThirdBehavior<GetOrder, Order>>();
			services.AddXPipelineBehavior<TouchOrder, ThirdVoidBehavior<TouchOrder>>();
		}

		return services.BuildServiceProvider();
	}
}
