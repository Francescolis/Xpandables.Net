using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class StreamMediatorTests
{
    [Fact]
    public async Task CreateStreamAsync_Typed_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildStreamProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Throws<ArgumentNullException>(() =>
            mediator.CreateStreamAsync<StreamRequest, string>(null!));
    }

    [Fact]
    public async Task CreateStreamAsync_Typed_ReturnsItems()
    {
        IServiceProvider provider = BuildStreamProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new StreamRequest("test");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamAsync<StreamRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.Equal(["test:0", "test:1", "test:2"], items);
    }

    [Fact]
    public async Task CreateStreamAsync_Typed_ForwardsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        IServiceProvider provider = BuildStreamProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        cts.Cancel();
        var request = new StreamRequest("cancel");

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (string _ in mediator.CreateStreamAsync<StreamRequest, string>(request, cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task CreateStreamAsync_Convenience_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildStreamProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Throws<ArgumentNullException>(() =>
            mediator.CreateStreamAsync<string>(null!));
    }

    [Fact]
    public async Task CreateStreamAsync_Convenience_ReturnsItems()
    {
        IServiceProvider provider = BuildStreamProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new StreamRequest("conv");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamAsync<StreamRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.Equal(["conv:0", "conv:1", "conv:2"], items);
    }

    [Fact]
    public async Task CreateStreamAsync_Convenience_WithValueTypeResponse()
    {
        IServiceProvider provider = BuildStreamIntProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new StreamIntRequest(42);
        List<int> items = [];

        await foreach (int item in mediator.CreateStreamAsync<StreamIntRequest, int>(request))
        {
            items.Add(item);
        }

        Assert.Equal([42, 84, 126], items);
    }

    [Fact]
    public async Task CreateStreamPagedAsync_Typed_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildPagedProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Throws<ArgumentNullException>(() =>
            mediator.CreateStreamPagedAsync<PagedRequest, string>(null!));
    }

    [Fact]
    public async Task CreateStreamPagedAsync_Typed_ReturnsItems()
    {
        IServiceProvider provider = BuildPagedProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new PagedRequest("paged");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamPagedAsync<PagedRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.Equal(["paged:0", "paged:1", "paged:2"], items);
    }

    [Fact]
    public async Task CreateStreamPagedAsync_Convenience_NullRequest_ThrowsArgumentNullException()
    {
        IServiceProvider provider = BuildPagedProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        Assert.Throws<ArgumentNullException>(() =>
            mediator.CreateStreamPagedAsync<string>(null!));
    }

    [Fact]
    public async Task CreateStreamPagedAsync_Convenience_ReturnsItems()
    {
        IServiceProvider provider = BuildPagedProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new PagedRequest("cpaged");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamPagedAsync<PagedRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.Equal(["cpaged:0", "cpaged:1", "cpaged:2"], items);
    }

    [Fact]
    public async Task StreamPipeline_WithBehavior_AppliesTransformation()
    {
        IServiceProvider provider = BuildStreamWithBehaviorProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new StreamRequest("pipe");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamAsync<StreamRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.All(items, item => Assert.StartsWith("BEHAVIOR:", item));
        Assert.Equal(["BEHAVIOR:pipe:0", "BEHAVIOR:pipe:1", "BEHAVIOR:pipe:2"], items);
    }

    [Fact]
    public async Task PagedStreamPipeline_WithBehavior_AppliesTransformation()
    {
        IServiceProvider provider = BuildPagedWithBehaviorProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new PagedRequest("ppipe");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamPagedAsync<PagedRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.All(items, item => Assert.StartsWith("PAGED:", item));
        Assert.Equal(["PAGED:ppipe:0", "PAGED:ppipe:1", "PAGED:ppipe:2"], items);
    }

    [Fact]
    public async Task StreamPipeline_WithPostBehavior_AppliesTransformation()
    {
        IServiceProvider provider = BuildStreamWithPostBehaviorProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new StreamRequest("post");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamAsync<StreamRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.All(items, item => Assert.EndsWith("|POST", item));
    }

    [Fact]
    public async Task PagedStreamPipeline_WithPostBehavior_AppliesTransformation()
    {
        IServiceProvider provider = BuildPagedWithPostBehaviorProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();

        var request = new PagedRequest("ppost");
        List<string> items = [];

        await foreach (string item in mediator.CreateStreamPagedAsync<PagedRequest, string>(request))
        {
            items.Add(item);
        }

        Assert.All(items, item => Assert.EndsWith("|PAGED_POST", item));
    }

    private static ServiceProvider BuildStreamProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamRequestHandler<StreamRequest, string, StreamHandler>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildStreamIntProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamRequestHandler<StreamIntRequest, int, StreamIntHandler>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildPagedProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamPagedRequestHandler<PagedRequest, string, PagedHandler>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildStreamWithBehaviorProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamRequestHandler<StreamRequest, string, StreamHandler>();
        services.AddXStreamPipelineBehavior<StreamRequest, string, TestStreamBehavior>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildPagedWithBehaviorProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamPagedRequestHandler<PagedRequest, string, PagedHandler>();
        services.AddXStreamPagedPipelineBehavior<PagedRequest, string, TestPagedBehavior>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildStreamWithPostBehaviorProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamRequestHandler<StreamRequest, string, StreamHandler>();
        services.AddXStreamPipelinePostBehavior<StreamRequest, string, TestStreamPostBehavior>();
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildPagedWithPostBehaviorProvider()
    {
        var services = new ServiceCollection();
        services.AddXMediator();
        services.AddXStreamPagedRequestHandler<PagedRequest, string, PagedHandler>();
        services.AddXStreamPagedPipelinePostBehavior<PagedRequest, string, TestPagedPostBehavior>();
        return services.BuildServiceProvider();
    }
}

// --- Stream test types ---

public sealed record StreamRequest(string Prefix) : IStreamRequest<string>;

public sealed class StreamHandler : IStreamRequestHandler<StreamRequest, string>
{
    public async IAsyncEnumerable<string> HandleAsync(StreamRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return $"{request.Prefix}:{i}";
        }
    }
}

public sealed record StreamIntRequest(int Base) : IStreamRequest<int>;

public sealed class StreamIntHandler : IStreamRequestHandler<StreamIntRequest, int>
{
    public async IAsyncEnumerable<int> HandleAsync(StreamIntRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return request.Base * (i + 1);
        }
    }
}

public sealed class TestStreamBehavior : IStreamPipelineBehavior<StreamRequest, string>
{
    public IAsyncEnumerable<string> HandleAsync(StreamRequest context, StreamRequestHandler<string> nextHandler, CancellationToken cancellationToken)
    {
        return Transform(nextHandler());
    }

    private static async IAsyncEnumerable<string> Transform(IAsyncEnumerable<string> inner)
    {
        await foreach (string item in inner)
        {
            yield return $"BEHAVIOR:{item}";
        }
    }
}

public sealed class TestStreamPostBehavior : IStreamPipelinePostBehavior<StreamRequest, string>
{
    public IAsyncEnumerable<string> HandleAsync(StreamRequest request, IAsyncEnumerable<string> response, CancellationToken cancellationToken)
    {
        return AppendPost(response);
    }

    private static async IAsyncEnumerable<string> AppendPost(IAsyncEnumerable<string> inner)
    {
        await foreach (string item in inner)
        {
            yield return $"{item}|POST";
        }
    }
}

// --- Paged stream test types ---

public sealed record PagedRequest(string Prefix) : IStreamPagedRequest<string>;

public sealed class PagedHandler : IStreamPagedRequestHandler<PagedRequest, string>
{
    public IAsyncPagedEnumerable<string> HandleAsync(PagedRequest request, CancellationToken ct)
    {
        return AsyncPagedEnumerable.Create(GenerateItems(request.Prefix, ct));
    }

    private static async IAsyncEnumerable<string> GenerateItems(string prefix, [EnumeratorCancellation] CancellationToken ct)
    {
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return $"{prefix}:{i}";
        }
    }
}

public sealed class TestPagedBehavior : IStreamPagedPipelineBehavior<PagedRequest, string>
{
    public IAsyncPagedEnumerable<string> HandleAsync(PagedRequest context, StreamPagedRequestHandler<string> nextHandler, CancellationToken cancellationToken)
    {
        return AsyncPagedEnumerable.Create(Transform(nextHandler()));
    }

    private static async IAsyncEnumerable<string> Transform(IAsyncEnumerable<string> inner)
    {
        await foreach (string item in inner)
        {
            yield return $"PAGED:{item}";
        }
    }
}

public sealed class TestPagedPostBehavior : IStreamPagedPipelinePostBehavior<PagedRequest, string>
{
    public IAsyncPagedEnumerable<string> HandleAsync(PagedRequest request, IAsyncPagedEnumerable<string> response, CancellationToken cancellationToken)
    {
        return AsyncPagedEnumerable.Create(AppendPost(response));
    }

    private static async IAsyncEnumerable<string> AppendPost(IAsyncEnumerable<string> inner)
    {
        await foreach (string item in inner)
        {
            yield return $"{item}|PAGED_POST";
        }
    }
}
