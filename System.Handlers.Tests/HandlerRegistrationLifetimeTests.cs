#pragma warning disable XHG001 // the private nested handler fixtures are registered by hand, not by the generator

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>A handler's lifetime can be chosen, and a decorated behavior is not registered again.</summary>
public sealed class HandlerRegistrationLifetimeTests
{
	[Fact]
	public void Handler_TakesALifetime_AndAnEarlierRegistrationWins()
	{
		var services = new ServiceCollection();
		services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>(ServiceLifetime.Singleton);
		services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>();
		services.AddXRequestHandler<VoidScopeProbeRequest, VoidScopeProbeHandler>(ServiceLifetime.Transient);
		services.AddXRequestHandlerException<ScopeProbeRequest, bool, ScopeProbeExceptionHandler>(ServiceLifetime.Transient);

		Assert.Equal(ServiceLifetime.Singleton, Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRequestHandler<ScopeProbeRequest, bool>)).Lifetime);
		Assert.Equal(ServiceLifetime.Transient, Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRequestHandler<VoidScopeProbeRequest>)).Lifetime);
		Assert.Equal(ServiceLifetime.Transient, Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRequestHandlerException<ScopeProbeRequest, bool>)).Lifetime);
	}

	[Fact]
	public void Behavior_RegisteredAgainAfterADecoration_StaysSingle()
	{
		var services = new ServiceCollection();
		services.AddXPipelineBehavior<IdempotentCommand, IdempotentCommandBehavior>();
		services.XTryDecorate<IPipelineBehavior<IdempotentCommand>>((inner, _) => inner);
		services.AddXPipelineBehavior<IdempotentCommand, IdempotentCommandBehavior>();

		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPipelineBehavior<IdempotentCommand>) && !descriptor.IsKeyedService);
	}

	private sealed class ScopeProbeExceptionHandler : IRequestHandlerException<ScopeProbeRequest, bool>
	{
		public ValueTask<bool> HandleAsync(ScopeProbeRequest request, Exception exception, CancellationToken cancellationToken = default) =>
			ValueTask.FromResult(false);
	}
}
