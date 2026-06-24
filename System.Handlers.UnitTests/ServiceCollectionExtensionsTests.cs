using System.Reflection;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.UnitTests;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddXMediator_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXMediator());
    }

    [Fact]
    public void AddXMediator_RegistersIMediatorAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddXMediator();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IMediator));
		Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    [Fact]
    public void AddXHandler_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXHandler<SvcTestRequest, string, SvcTestHandler>());
    }

    [Fact]
    public void AddXHandler_RegistersDispatcherAsSingletonAndHandlerAsScoped()
    {
        var services = new ServiceCollection();
        services.AddXHandler<SvcTestRequest, string, SvcTestHandler>();

		ServiceDescriptor dispatcherDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IRequestDispatcher<string>));
        Assert.Equal(ServiceLifetime.Singleton, dispatcherDescriptor.Lifetime);

		ServiceDescriptor handlerDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IRequestHandler<SvcTestRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, handlerDescriptor.Lifetime);
        Assert.Equal(typeof(SvcTestHandler), handlerDescriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelineBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelineBehavior<SvcTestRequest, string, DummyBehavior>());
    }

    [Fact]
    public void AddXPipelineBehavior_RegistersScopedBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelineBehavior<SvcTestRequest, string, DummyBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<SvcTestRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelinePreBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelinePreBehavior<SvcTestRequest, string, DummyPreBehavior>());
    }

    [Fact]
    public void AddXPipelinePreBehavior_RegistersScopedPreBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelinePreBehavior<SvcTestRequest, string, DummyPreBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelinePreBehavior<SvcTestRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyPreBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelinePostBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelinePostBehavior<SvcTestRequest, string, DummyPostBehavior>());
    }

    [Fact]
    public void AddXPipelinePostBehavior_RegistersScopedPostBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelinePostBehavior<SvcTestRequest, string, DummyPostBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelinePostBehavior<SvcTestRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyPostBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXHandlerException_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXHandlerException<SvcTestRequest, string, DummyExceptionHandler>());
    }

    [Fact]
    public void AddXHandlerException_RegistersScopedExceptionHandler()
    {
        var services = new ServiceCollection();
        services.AddXHandlerException<SvcTestRequest, string, DummyExceptionHandler>();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IRequestHandlerException<SvcTestRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyExceptionHandler), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXAuthorizationBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXAuthorizationBehavior());
    }

    [Fact]
    public void AddXAuthorizationBehavior_RegistersOpenGenericBehavior()
    {
        var services = new ServiceCollection();
        services.AddXAuthorizationBehavior();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<,>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(AuthorizationBehavior<,>), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXCachingBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXCachingBehavior());
    }

    [Fact]
    public void AddXCachingBehavior_RegistersOpenGenericBehavior()
    {
        var services = new ServiceCollection();
        services.AddXCachingBehavior();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<,>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(CachingBehavior<,>), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXExceptionBehavior_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXExceptionBehavior());
    }

    [Fact]
    public void AddXExceptionBehavior_RegistersOpenGenericBehavior()
    {
        var services = new ServiceCollection();
        services.AddXExceptionBehavior();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<,>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(ExceptionBehavior<,>), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXHandlers_WhenServicesNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXHandlers());
    }

    [Fact]
    public void AddXHandlers_WithAssembly_ScansAndRegistersHandlers()
    {
        var services = new ServiceCollection();
        services.AddXHandlers(typeof(ServiceCollectionExtensionsTests).Assembly);

        Assert.Contains(services, d => d.ServiceType == typeof(IRequestHandler<SvcTestRequest, string>));
        Assert.Contains(services, d => d.ServiceType == typeof(IRequestDispatcher<string>));
    }
}

public sealed record SvcTestRequest(string Value) : IRequest<string>;

public sealed class SvcTestHandler : IRequestHandler<SvcTestRequest, string>
{
    public ValueTask<string> HandleAsync(SvcTestRequest request, CancellationToken ct)
        => ValueTask.FromResult($"Handled:{request.Value}");
}

public sealed class DummyBehavior : IPipelineBehavior<SvcTestRequest, string>
{
    public ValueTask<string> HandleAsync(SvcTestRequest request, RequestHandler<string> next, CancellationToken ct) => next();
}

public sealed class DummyPreBehavior : IPipelinePreBehavior<SvcTestRequest, string>
{
    public ValueTask<string> HandleAsync(SvcTestRequest request, CancellationToken ct) => ValueTask.FromResult<string>(null!);
}

public sealed class DummyPostBehavior : IPipelinePostBehavior<SvcTestRequest, string>
{
    public ValueTask<string> HandleAsync(SvcTestRequest request, string response, CancellationToken ct) => ValueTask.FromResult(response);
}

public sealed class DummyExceptionHandler : IRequestHandlerException<SvcTestRequest, string>
{
    public ValueTask<string> HandleAsync(SvcTestRequest request, Exception exception, CancellationToken ct) => ValueTask.FromResult("handled");
}
