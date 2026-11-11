using System.Diagnostics.CodeAnalysis;
using System.Handlers.Generated;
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
		services.AddXExceptionBehavior<RegisteredQuery, string>();
		services.AddXExceptionBehavior<RegisteredQuery, string>();
		services.AddXRequestHandler<RegisteredQuery, string, RegisteredQueryHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		// The closed registration, added twice, is added once.
		IPipelineBehavior<RegisteredQuery, string> behavior = Assert.Single(scope.ServiceProvider.GetServices<IPipelineBehavior<RegisteredQuery, string>>());
		Assert.IsType<ExceptionBehavior<RegisteredQuery, string>>(behavior);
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

	[Fact]
	public void CachingBehaviors_ShareOneRequestCache()
	{
		var services = new ServiceCollection();
		services
			.AddXCachingBehavior<RegisteredCommand>()
			.AddXCachingBehavior<RegisteredQuery, string>();
		using ServiceProvider provider = services.BuildServiceProvider();

		RequestCache cache = provider.GetRequiredService<RequestCache>();

		Assert.Same(cache, provider.GetRequiredService<IRequestCache>());
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(RequestCache));
		Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRequestCache));
	}

	[Fact]
	public void Library_HasNoTrimmingOrDynamicCodeRequirement()
	{
		const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

		string[] annotated = [.. typeof(IMediator).Assembly.GetTypes()
			.SelectMany(type => type.GetMethods(All).Cast<MemberInfo>().Concat(type.GetConstructors(All)))
			.Where(member => member.IsDefined(typeof(RequiresUnreferencedCodeAttribute)) || member.IsDefined(typeof(RequiresDynamicCodeAttribute)))
			.Select(member => $"{member.DeclaringType}.{member.Name}")];

		Assert.Empty(annotated);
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
	public void GeneratedRegistration_RegistersTheAssemblyHandlers()
	{
		var services = new ServiceCollection();

		services.AddXSystemHandlersTestsHandlers();

		Assert.Contains(services, descriptor =>
			descriptor.ServiceType == typeof(IRequestHandler<RegisteredQuery, string>) && descriptor.ImplementationType == typeof(RegisteredQueryHandler));
		// The memory cache of the caching behavior brings its own open-generic options services: only ours must be
		// closed.
		Assert.DoesNotContain(services, descriptor =>
			descriptor.ServiceType.ContainsGenericParameters
			&& descriptor.ServiceType.Namespace?.StartsWith("System.Handlers", StringComparison.Ordinal) == true);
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
