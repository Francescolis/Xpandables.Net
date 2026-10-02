using System.Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Deferred minor H6 (owner: idempotent): registering a user behavior twice, directly or through a second call of the
/// generated <c>AddX{Assembly}Handlers</c>, registers it once; the behavior would otherwise run twice per request.
/// </summary>
public sealed class BehaviorRegistrationIdempotenceTests
{
	[Fact]
	public void EveryBehaviorRegistration_CalledTwice_RegistersOnce()
	{
		var services = new ServiceCollection();

		for (int i = 0; i < 2; i++)
		{
			services.AddXPipelineBehavior<IdempotentCommand, IdempotentCommandBehavior>();
			services.AddXPipelineBehavior<OrderPing, string, OrderBehaviorA>();
			services.AddXPipelinePreBehavior<OrderPing, OrderPreBehavior>();
			services.AddXPipelinePostBehavior<IdempotentCommand, IdempotentCommandPostBehavior>();
			services.AddXPipelinePostBehavior<OrderPing, string, OrderPostBehavior>();
			services.AddXStreamPipelineBehavior<StreamRequest, string, TestStreamBehavior>();
			services.AddXStreamPagedPipelineBehavior<PagedRequest, string, TestPagedBehavior>();
			services.AddXStreamPipelinePostBehavior<StreamRequest, string, TestStreamPostBehavior>();
			services.AddXStreamPagedPipelinePostBehavior<PagedRequest, string, TestPagedPostBehavior>();
		}

		Assert.Equal(9, services.Count);
		Assert.Equal(9, services.Select(descriptor => (descriptor.ServiceType, descriptor.ImplementationType)).Distinct().Count());
	}

	[Fact]
	public void GeneratedRegistration_CalledTwice_RegistersNothingMore()
	{
		var services = new ServiceCollection();
		HandlerBehaviors behaviors = HandlerBehaviors.Exception | HandlerBehaviors.Authorization | HandlerBehaviors.Caching;

		services.AddXSystemHandlersTestsHandlers(behaviors);
		int registered = services.Count;
		services.AddXSystemHandlersTestsHandlers(behaviors);

		Assert.Equal(registered, services.Count);
	}

	[Fact]
	public void TwoBehaviorsOfOneRequest_AreBothKept()
	{
		var services = new ServiceCollection();

		services.AddXPipelineBehavior<OrderPing, string, OrderBehaviorA>();
		services.AddXPipelineBehavior<OrderPing, string, OrderBehaviorB>();

		Assert.Equal(2, services.Count(descriptor => descriptor.ServiceType == typeof(IPipelineBehavior<OrderPing, string>)));
	}
}

public sealed record IdempotentCommand : IRequest;

public sealed class IdempotentCommandBehavior : IPipelineBehavior<IdempotentCommand>
{
	public ValueTask HandleAsync(IdempotentCommand context, RequestHandler nextHandler, CancellationToken cancellationToken) => nextHandler();
}

public sealed class IdempotentCommandPostBehavior : IPipelinePostBehavior<IdempotentCommand>
{
	public ValueTask HandleAsync(IdempotentCommand request, CancellationToken cancellationToken = default) => default;
}
