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
    public async Task SendAsync_WithNonGenericOverload_DispatchesCorrectly()
    {
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.SendAsync<string>(new MediatorTestRequest("world"));

        Assert.Equal("Processed:world", result);
    }

    [Fact]
    public async Task SendAsync_WithNonGenericOverload_NullRequest_ThrowsArgumentNullException()
    {
		ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mediator.SendAsync<string>(null!).AsTask());
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXHandler<MediatorTestRequest, string, MediatorTestHandler>();
        return services.BuildServiceProvider();
    }
}

public sealed record MediatorTestRequest(string Value) : IRequest<string>;

public sealed class MediatorTestHandler : IRequestHandler<MediatorTestRequest, string>
{
    public ValueTask<string> HandleAsync(MediatorTestRequest request, CancellationToken ct)
        => ValueTask.FromResult($"Processed:{request.Value}");
}
