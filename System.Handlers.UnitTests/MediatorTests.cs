using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.UnitTests;

public sealed class MediatorTests
{
    [Fact]
    public async Task SendAsync_NullRequest_ThrowsArgumentNullException()
    {
        ServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mediator.SendAsync<MediatorTestRequest, string>(null!).AsTask());
    }

    [Fact]
    public async Task SendAsync_WithExplicitTypes_DispatchesToHandler()
    {
        ServiceProvider provider = BuildProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.SendAsync<MediatorTestRequest, string>(new MediatorTestRequest("hello"));

        Assert.Equal("Processed:hello", result);
    }

    [Fact]
    public async Task SendAsync_VoidRequest_DispatchesToVoidHandler()
    {
        ServiceProvider provider = BuildVoidProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await mediator.SendAsync(new VoidTestRequest("done"));

        Assert.True(VoidTestHandler.LastValue is "done");
    }

    [Fact]
    public async Task SendAsync_VoidRequest_Null_ThrowsArgumentNullException()
    {
        ServiceProvider provider = BuildVoidProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mediator.SendAsync((VoidTestRequest)null!).AsTask());
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXRequestHandler<MediatorTestRequest, string, MediatorTestHandler>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildVoidProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXRequestHandler<VoidTestRequest, VoidTestHandler>();
        return services.BuildServiceProvider();
    }
}

public sealed record MediatorTestRequest(string Value) : IRequest<string>;

public sealed class MediatorTestHandler : IRequestHandler<MediatorTestRequest, string>
{
    public ValueTask<string> HandleAsync(MediatorTestRequest request, CancellationToken ct)
        => ValueTask.FromResult($"Processed:{request.Value}");
}

public sealed record VoidTestRequest(string Value) : IRequest;

public sealed class VoidTestHandler : IRequestHandler<VoidTestRequest>
{
    public static string? LastValue { get; private set; }

    public ValueTask HandleAsync(VoidTestRequest request, CancellationToken ct)
    {
        LastValue = request?.Value;
        return ValueTask.CompletedTask;
    }
}
