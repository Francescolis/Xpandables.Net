using System.Reflection;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddXMediator_NullServices_ThrowsArgumentNullException()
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
    public void AddXMediator_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXMediator();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXHandler_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXHandler<SvcRequest, string, SvcHandler>());
    }

    [Fact]
    public void AddXHandler_RegistersDispatcherAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddXHandler<SvcRequest, string, SvcHandler>();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IRequestDispatcher<string>));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    [Fact]
    public void AddXHandler_RegistersHandlerAsScoped()
    {
        var services = new ServiceCollection();
        services.AddXHandler<SvcRequest, string, SvcHandler>();

		ServiceDescriptor descriptor = Assert.Single(services, d =>
            d.ServiceType == typeof(IRequestHandler<SvcRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(SvcHandler), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXHandler_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXHandler<SvcRequest, string, SvcHandler>();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXPipelineBehavior_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelineBehavior<SvcRequest, string, DummyBehavior>());
    }

    [Fact]
    public void AddXPipelineBehavior_RegistersScopedBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelineBehavior<SvcRequest, string, DummyBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d =>
            d.ServiceType == typeof(IPipelineBehavior<SvcRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelineBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXPipelineBehavior<SvcRequest, string, DummyBehavior>();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXPipelinePreBehavior_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelinePreBehavior<SvcRequest, string, DummyPreBehavior>());
    }

    [Fact]
    public void AddXPipelinePreBehavior_RegistersScopedPreBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelinePreBehavior<SvcRequest, string, DummyPreBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d =>
            d.ServiceType == typeof(IPipelinePreBehavior<SvcRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyPreBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelinePreBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXPipelinePreBehavior<SvcRequest, string, DummyPreBehavior>();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXPipelinePostBehavior_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXPipelinePostBehavior<SvcRequest, string, DummyPostBehavior>());
    }

    [Fact]
    public void AddXPipelinePostBehavior_RegistersScopedPostBehavior()
    {
        var services = new ServiceCollection();
        services.AddXPipelinePostBehavior<SvcRequest, string, DummyPostBehavior>();

		ServiceDescriptor descriptor = Assert.Single(services, d =>
            d.ServiceType == typeof(IPipelinePostBehavior<SvcRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyPostBehavior), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXPipelinePostBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXPipelinePostBehavior<SvcRequest, string, DummyPostBehavior>();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXHandlerException_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ((IServiceCollection)null!).AddXHandlerException<SvcRequest, string, DummyExceptionHandler>());
    }

    [Fact]
    public void AddXHandlerException_RegistersScopedExceptionHandler()
    {
        var services = new ServiceCollection();
        services.AddXHandlerException<SvcRequest, string, DummyExceptionHandler>();

		ServiceDescriptor descriptor = Assert.Single(services, d =>
            d.ServiceType == typeof(IRequestHandlerException<SvcRequest, string>));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(DummyExceptionHandler), descriptor.ImplementationType);
    }

    [Fact]
    public void AddXHandlerException_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXHandlerException<SvcRequest, string, DummyExceptionHandler>();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXAuthorizationBehavior_NullServices_ThrowsArgumentNullException()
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
    public void AddXAuthorizationBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXAuthorizationBehavior();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXCachingBehavior_NullServices_ThrowsArgumentNullException()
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
    public void AddXCachingBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXCachingBehavior();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXExceptionBehavior_NullServices_ThrowsArgumentNullException()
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
    public void AddXExceptionBehavior_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXExceptionBehavior();
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXHandlers_NullServices_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddXHandlers());
    }

    [Fact]
    public void AddXHandlers_WithAssembly_ScansAndRegistersHandlers()
    {
        var services = new ServiceCollection();
        services.AddXHandlers(typeof(ServiceCollectionExtensionsTests).Assembly);

        Assert.Contains(services, d => d.ServiceType == typeof(IRequestHandler<SvcRequest, string>));
        Assert.Contains(services, d => d.ServiceType == typeof(IRequestDispatcher<string>));
    }

    [Fact]
    public void AddXHandlers_WithNoAssemblies_UsesCallingAssembly()
    {
        var services = new ServiceCollection();
        services.AddXHandlers();

        Assert.Contains(services, d => d.ServiceType == typeof(IRequestHandler<SvcRequest, string>));
    }

    [Fact]
    public void AddXHandlers_ReturnsSameCollection()
    {
        var services = new ServiceCollection();
        IServiceCollection result = services.AddXHandlers(typeof(ServiceCollectionExtensionsTests).Assembly);
        Assert.Same(services, result);
    }

    [Fact]
    public void AddXHandlers_WithEmptyAssemblies_UsesCallingAssembly()
    {
        var services = new ServiceCollection();
        services.AddXHandlers(Array.Empty<Assembly>());

        Assert.Contains(services, d => d.ServiceType == typeof(IRequestHandler<SvcRequest, string>));
    }
}

public sealed record SvcRequest(string Value) : IRequest<string>;

public sealed class SvcHandler : IRequestHandler<SvcRequest, string>
{
    public ValueTask<string> HandleAsync(SvcRequest request, CancellationToken ct)
        => ValueTask.FromResult($"Handled:{request.Value}");
}

public sealed class DummyBehavior : IPipelineBehavior<SvcRequest, string>
{
    public ValueTask<string> HandleAsync(SvcRequest request, RequestHandler<string> next, CancellationToken ct)
        => next();
}

public sealed class DummyPreBehavior : IPipelinePreBehavior<SvcRequest, string>
{
    public ValueTask<string> HandleAsync(SvcRequest request, CancellationToken ct)
        => ValueTask.FromResult<string>(null!);
}

public sealed class DummyPostBehavior : IPipelinePostBehavior<SvcRequest, string>
{
    public ValueTask<string> HandleAsync(SvcRequest request, string response, CancellationToken ct)
        => ValueTask.FromResult(response);
}

public sealed class DummyExceptionHandler : IRequestHandlerException<SvcRequest, string>
{
    public ValueTask<string> HandleAsync(SvcRequest request, Exception exception, CancellationToken ct)
        => ValueTask.FromResult("handled");
}
