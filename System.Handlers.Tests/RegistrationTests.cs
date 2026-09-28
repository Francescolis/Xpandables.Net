using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class RegistrationTests
{
	[Fact]
	public async Task BuiltIns_RegisteredTwice_RunOnce()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXExceptionBehavior();
		services.AddXExceptionBehavior();
		services.AddXExceptionBehavior<RegisteredQuery, string>();
		services.AddXExceptionBehavior<RegisteredQuery, string>();
		services.AddXRequestHandler<RegisteredQuery, string, RegisteredQueryHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IPipelineBehavior<RegisteredQuery, string>[] behaviors = [.. scope.ServiceProvider.GetServices<IPipelineBehavior<RegisteredQuery, string>>()];

		// One open registration and one closed registration: each added once.
		Assert.Equal(2, behaviors.Length);
		Assert.All(behaviors, behavior => Assert.IsType<ExceptionBehavior<RegisteredQuery, string>>(behavior));
	}

	[Fact]
	public void ClosedBuiltIns_RegisterClosedDescriptors()
	{
		var services = new ServiceCollection();

		services
			.AddXExceptionBehavior<RegisteredCommand>()
			.AddXExceptionBehavior<RegisteredQuery, string>()
			.AddXStreamExceptionBehavior<RegisteredStream, int>()
			.AddXStreamPagedExceptionBehavior<RegisteredPaged, int>()
			.AddXAuthorizationBehavior<RegisteredCommand>()
			.AddXAuthorizationBehavior<RegisteredQuery, string>()
			.AddXStreamAuthorizationBehavior<RegisteredStream, int>()
			.AddXStreamPagedAuthorizationBehavior<RegisteredPaged, int>()
			.AddXCachingBehavior<RegisteredCommand>()
			.AddXCachingBehavior<RegisteredQuery, string>();

		AssertRegistered<IPipelineBehavior<RegisteredCommand>, ExceptionBehavior<RegisteredCommand>>(services);
		AssertRegistered<IPipelineBehavior<RegisteredQuery, string>, ExceptionBehavior<RegisteredQuery, string>>(services);
		AssertRegistered<IStreamPipelineBehavior<RegisteredStream, int>, StreamExceptionBehavior<RegisteredStream, int>>(services);
		AssertRegistered<IStreamPagedPipelineBehavior<RegisteredPaged, int>, PagedExceptionBehavior<RegisteredPaged, int>>(services);
		AssertRegistered<IPipelineBehavior<RegisteredCommand>, AuthorizationBehavior<RegisteredCommand>>(services);
		AssertRegistered<IPipelineBehavior<RegisteredQuery, string>, AuthorizationBehavior<RegisteredQuery, string>>(services);
		AssertRegistered<IStreamPipelineBehavior<RegisteredStream, int>, StreamAuthorizationBehavior<RegisteredStream, int>>(services);
		AssertRegistered<IStreamPagedPipelineBehavior<RegisteredPaged, int>, PagedAuthorizationBehavior<RegisteredPaged, int>>(services);
		AssertRegistered<IPipelineBehavior<RegisteredCommand>, CachingBehavior<RegisteredCommand>>(services);
		AssertRegistered<IPipelineBehavior<RegisteredQuery, string>, CachingBehavior<RegisteredQuery, string>>(services);
		Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(Microsoft.Extensions.Caching.Memory.IMemoryCache));
	}

	[Theory]
	[InlineData(nameof(HandlerServiceCollectionExtensions.AddXExceptionBehavior))]
	[InlineData(nameof(HandlerServiceCollectionExtensions.AddXAuthorizationBehavior))]
	[InlineData(nameof(HandlerServiceCollectionExtensions.AddXCachingBehavior))]
	public void OpenGenericBuiltIns_AreRequiresDynamicCode(string name)
	{
		MethodInfo method = typeof(HandlerServiceCollectionExtensions).GetMethods()
			.Single(candidate => candidate.Name == name && !candidate.IsGenericMethodDefinition);

		Assert.NotNull(method.GetCustomAttribute<RequiresDynamicCodeAttribute>());
	}

	[Fact]
	public async Task StreamAndPagedExceptionHandlers_AreRegisteredAndUsed()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXStreamRequestHandler<RegisteredStream, int, FailingStreamHandler>();
		services.AddXStreamPagedRequestHandler<RegisteredPaged, int, FailingPagedHandler>();
		services.AddXStreamExceptionBehavior<RegisteredStream, int>();
		services.AddXStreamPagedExceptionBehavior<RegisteredPaged, int>();
		services.AddXStreamRequestHandlerException<RegisteredStream, int, RegisteredFallback>();
		services.AddXStreamPagedRequestHandlerException<RegisteredPaged, int, RegisteredFallback>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		List<int> stream = await mediator.CreateStreamAsync<RegisteredStream, int>(new RegisteredStream()).ToListAsync();
		List<int> paged = await mediator.CreateStreamPagedAsync<RegisteredPaged, int>(new RegisteredPaged()).ToListAsync();

		Assert.Equal([-1], stream);
		Assert.Equal([-1], paged);
	}

	[Fact]
	public void Scanning_RegistersOpenGenericBehaviorsAsOpenGenerics()
	{
		var services = new ServiceCollection();

		services.AddXPipelineBehaviors(typeof(RegistrationTests).Assembly);

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IPipelineBehavior<,>) && descriptor.ImplementationType == typeof(ScannedOpenBehavior<,>));
		Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.ContainsGenericParameters && !descriptor.ServiceType.IsGenericTypeDefinition);
	}

	[Fact]
	public void Scanning_RegistersNonSealedClassesAndEveryInterface()
	{
		var services = new ServiceCollection();

		services.AddXRequestHandlers(typeof(RegistrationTests).Assembly);

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IRequestHandler<ScannedQuery, string>) && descriptor.ImplementationType == typeof(ScannedTwoWayHandler));
		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IRequestHandlerException<ScannedQuery, string>) && descriptor.ImplementationType == typeof(ScannedTwoWayHandler));
		Assert.DoesNotContain(services, descriptor => descriptor.ImplementationType == typeof(ScannedAbstractHandler));
	}

	[Fact]
	public void Scanning_Twice_DoesNotDuplicateBehaviors()
	{
		var services = new ServiceCollection();

		services.AddXPipelineBehaviors(typeof(RegistrationTests).Assembly);
		int once = services.Count;
		services.AddXPipelineBehaviors(typeof(RegistrationTests).Assembly);

		Assert.Equal(once, services.Count);
	}

	private static void AssertRegistered<TService, TImplementation>(IServiceCollection services) =>
		Assert.Single(services, descriptor =>
			descriptor.ServiceType == typeof(TService)
			&& descriptor.ImplementationType == typeof(TImplementation)
			&& descriptor.Lifetime == ServiceLifetime.Scoped);
}

public sealed record RegisteredCommand : IRequest, IAuthorizedRequest, ICacheableRequest
{
	public string CacheKey => "command";
}

public sealed record RegisteredQuery : IRequest<string>, IAuthorizedRequest, ICacheableRequest
{
	public string CacheKey => "query";
}

public sealed record RegisteredStream : IStreamRequest<int>, IAuthorizedRequest;

public sealed record RegisteredPaged : IStreamPagedRequest<int>, IAuthorizedRequest;

public sealed class RegisteredQueryHandler : IRequestHandler<RegisteredQuery, string>
{
	public ValueTask<string> HandleAsync(RegisteredQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("ok");
}

public sealed class FailingStreamHandler : IStreamRequestHandler<RegisteredStream, int>
{
	public async IAsyncEnumerable<int> HandleAsync(RegisteredStream request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await Task.Yield();
		throw new InvalidOperationException("stream failed");
#pragma warning disable CS0162 // An iterator needs a yield.
		yield break;
#pragma warning restore CS0162
	}
}

public sealed class FailingPagedHandler : IStreamPagedRequestHandler<RegisteredPaged, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(RegisteredPaged request, CancellationToken cancellationToken = default) =>
		throw new InvalidOperationException("paged failed");
}

public sealed class RegisteredFallback :
	IRequestHandlerException<RegisteredStream, int>,
	IRequestHandlerException<RegisteredPaged, int>
{
	public ValueTask<int> HandleAsync(RegisteredStream request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);

	public ValueTask<int> HandleAsync(RegisteredPaged request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(-1);
}

public sealed class ScannedOpenBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>
{
	public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken = default) =>
		nextHandler();
}

public sealed record ScannedQuery : IRequest<string>;

public class ScannedTwoWayHandler : IRequestHandler<ScannedQuery, string>, IRequestHandlerException<ScannedQuery, string>
{
	public ValueTask<string> HandleAsync(ScannedQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("ok");

	public ValueTask<string> HandleAsync(ScannedQuery request, Exception exception, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("recovered");
}

public abstract class ScannedAbstractHandler : IRequestHandler<ScannedQuery, string>
{
	public abstract ValueTask<string> HandleAsync(ScannedQuery request, CancellationToken cancellationToken = default);
}
