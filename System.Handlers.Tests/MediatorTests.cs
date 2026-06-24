using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class MediatorTests
{
    [Fact]
    public async Task SendAsync_Generic_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mediator.SendAsync<MediatorRequest, string>(null!).AsTask());
    }

    [Fact]
    public async Task SendAsync_NonGeneric_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mediator.SendAsync<string>(null!).AsTask());
    }

    [Fact]
    public async Task SendAsync_Generic_DispatchesToHandlerAndReturnsResponse()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<MediatorRequest, string>(new MediatorRequest("hello"));

        Assert.Equal("Processed:hello", result);
    }

    [Fact]
    public async Task SendAsync_NonGeneric_DispatchesToHandlerAndReturnsResponse()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<string>(new MediatorRequest("world"));

        Assert.Equal("Processed:world", result);
    }

    [Fact]
    public async Task SendAsync_Generic_ForwardsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        IServiceProvider provider = BuildProviderWithCancellationHandler();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            mediator.SendAsync<MediatorCancellationRequest, string>(
                new MediatorCancellationRequest(), cts.Token).AsTask());
    }

    [Fact]
    public async Task SendAsync_NonGeneric_ForwardsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        IServiceProvider provider = BuildProviderWithCancellationHandler();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            mediator.SendAsync<string>(new MediatorCancellationRequest(), cts.Token).AsTask());
    }

    [Fact]
    public async Task SendAsync_Generic_MultipleDispatches_EachGetsOwnHandlerScope()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new MediatorRequest("test");

        string first = await mediator.SendAsync<MediatorRequest, string>(request);
        string second = await mediator.SendAsync<MediatorRequest, string>(request);

        Assert.Equal("Processed:test", first);
        Assert.Equal("Processed:test", second);
    }

    [Fact]
    public async Task SendAsync_NonGeneric_MultipleDispatches_EachGetsOwnHandlerScope()
    {
        IServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new MediatorRequest("test");

        string first = await mediator.SendAsync<string>(request);
        string second = await mediator.SendAsync<string>(request);

        Assert.Equal("Processed:test", first);
        Assert.Equal("Processed:test", second);
    }

    private static ServiceProvider BuildProvider()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXHandler<MediatorRequest, string, MediatorHandler>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildProviderWithCancellationHandler()
    {
        ServiceCollection services = new();
        services.AddXMediator();
        services.AddXHandler<MediatorCancellationRequest, string, MediatorCancellationHandler>();
        return services.BuildServiceProvider();
    }
}

public sealed record MediatorRequest(string Value) : IRequest<string>;

public sealed class MediatorHandler : IRequestHandler<MediatorRequest, string>
{
    public ValueTask<string> HandleAsync(MediatorRequest request, CancellationToken ct)
        => ValueTask.FromResult($"Processed:{request.Value}");
}

public sealed record MediatorCancellationRequest : IRequest<string>;

public sealed class MediatorCancellationHandler : IRequestHandler<MediatorCancellationRequest, string>
{
    public ValueTask<string> HandleAsync(MediatorCancellationRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult("ok");
    }
}
