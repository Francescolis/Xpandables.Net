using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class HandlerRegistrationsTests
{
	[Fact]
	public async Task Pipeline_OrdersPreBehaviorsAndPostBehaviors_ByHandlerOptions()
	{
		var log = new OrderLog();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddSingleton(new HandlerOptions
		{
			BehaviorOrders =
			[
				new() { PipelineName = nameof(OrderBehaviorB), Order = 0 },
				new() { PipelineName = nameof(OrderBehaviorA), Order = 1 }
			],
			PreBehaviorOrders = [new() { PipelineName = nameof(OrderPreBehavior), Order = 0 }],
			PostBehaviorOrders = [new() { PipelineName = nameof(OrderPostBehavior), Order = 0 }]
		});
		services.AddXRequestHandler<OrderPing, string, OrderPingHandler>();
		services.AddXPipelineBehavior<OrderPing, string, OrderBehaviorA>();
		services.AddXPipelineBehavior<OrderPing, string, OrderBehaviorB>();
		services.AddXPipelinePreBehavior<OrderPing, OrderPreBehavior>();
		services.AddXPipelinePostBehavior<OrderPing, string, OrderPostBehavior>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		string result = await mediator.SendAsync<OrderPing, string>(new OrderPing("Hello"));

		Assert.Equal("Handler:Hello|POST|A|B", result);
		// Ordered below PreBehaviorsOrder (35), both behaviors run outside the pre-behavior; the post-behavior runs
		// inside them.
		Assert.Equal(["B_BEFORE", "A_BEFORE", "PRE", "HANDLER", "POST", "A_AFTER", "B_AFTER"], log.Entries);
	}
}

public sealed class OrderLog
{
	public List<string> Entries { get; } = [];
}

public sealed record OrderPing(string Message) : IRequest<string>;

public sealed class OrderPingHandler(OrderLog log) : IRequestHandler<OrderPing, string>
{
	public ValueTask<string> HandleAsync(OrderPing request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("HANDLER");
		return ValueTask.FromResult($"Handler:{request.Message}");
	}
}

public sealed class OrderBehaviorA(OrderLog log) : IPipelineBehavior<OrderPing, string>
{
	public async ValueTask<string> HandleAsync(OrderPing request, RequestHandler<string> next, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("A_BEFORE");
		string result = await next();
		log.Entries.Add("A_AFTER");
		return result + "|A";
	}
}

public sealed class OrderBehaviorB(OrderLog log) : IPipelineBehavior<OrderPing, string>
{
	public async ValueTask<string> HandleAsync(OrderPing request, RequestHandler<string> next, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("B_BEFORE");
		string result = await next();
		log.Entries.Add("B_AFTER");
		return result + "|B";
	}
}

public sealed class OrderPreBehavior(OrderLog log) : IPipelinePreBehavior<OrderPing>
{
	public ValueTask HandleAsync(OrderPing request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("PRE");
		return ValueTask.CompletedTask;
	}
}

public sealed class OrderPostBehavior(OrderLog log) : IPipelinePostBehavior<OrderPing, string>
{
	public ValueTask<string> HandleAsync(OrderPing request, string response, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("POST");
		return ValueTask.FromResult(response + "|POST");
	}
}
