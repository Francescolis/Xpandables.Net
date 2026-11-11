using System.Security.Claims;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class PipelineIntegrationTests
{
    [Fact]
    public async Task FullPipeline_WithAllBehaviors_ExecutesInCorrectOrder()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildFullPipelineProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("test");

        string result = await mediator.SendAsync<FullPipelineRequest, string>(request);

        Assert.Equal("Handler:test|POST", result);

        var log = PipelineLog.Entries.ToList();
        Assert.Contains("PRE", log);
        Assert.Contains("HANDLER", log);
        Assert.Contains("POST", log);
        Assert.DoesNotContain("EXCEPTION_HANDLER", log);

        int preIdx = log.IndexOf("PRE");
        int handlerIdx = log.IndexOf("HANDLER");
        int postIdx = log.IndexOf("POST");

        Assert.True(preIdx < handlerIdx, "Pre should execute before handler");
        Assert.True(handlerIdx < postIdx, "Post should execute after handler");
    }

    [Fact]
    public async Task FullPipeline_WithException_InvokesExceptionHandler()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildFullPipelineProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("throw");

        string result = await mediator.SendAsync<FullPipelineRequest, string>(request);

        // The failure skips the post-behavior, which runs inside the exception behavior.
        Assert.Equal("HANDLED_BY_EXCEPTION_HANDLER", result);
        Assert.Contains("EXCEPTION_HANDLER", PipelineLog.Entries);
    }

    [Fact]
    public async Task FullPipeline_CachesResult_ReturnsCachedOnSecondCall()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildFullPipelineProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("cache_me");
        FullPipelineHandler.CallCount = 0;

        string first = await mediator.SendAsync<FullPipelineRequest, string>(request);
        PipelineLog.Clear();
        string second = await mediator.SendAsync<FullPipelineRequest, string>(request);

        Assert.Equal("Handler:cache_me|POST", first);
        Assert.Equal("Handler:cache_me|POST", second);
        Assert.Equal(1, FullPipelineHandler.CallCount);
        Assert.DoesNotContain("PRE", PipelineLog.Entries);
        Assert.DoesNotContain("POST", PipelineLog.Entries);
    }

    [Fact]
    public async Task FullPipeline_UnauthenticatedUser_AuthorizationDelegatesToExceptionHandler()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildFullPipelineProvider(unauthenticated: true);
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("unauth");

        string result = await mediator.SendAsync<FullPipelineRequest, string>(request);

        // The failure skips the post-behavior, which runs inside the exception behavior.
        Assert.Equal("HANDLED_BY_EXCEPTION_HANDLER", result);
        Assert.Contains("EXCEPTION_HANDLER", PipelineLog.Entries);
    }

    [Fact]
    public async Task FullPipeline_UnauthenticatedNoExceptionHandler_ThrowsAuthenticationException()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildNoExceptionPipelineProvider(unauthenticated: true);
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("unauth");

        await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(() =>
            mediator.SendAsync<FullPipelineRequest, string>(request).AsTask());
    }

    [Fact]
    public async Task FullPipeline_ViaGenericSendAsync_ExecutesCorrectly()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildFullPipelineProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("nongen");

        string result = await mediator.SendAsync<FullPipelineRequest, string>(request);

        Assert.Equal("Handler:nongen|POST", result);
    }

    [Fact]
    public async Task FullPipeline_CancellationDuringHandler_CancelsPipeline()
    {
        using var cts = new CancellationTokenSource();
        PipelineLog.Clear();

        ServiceProvider provider = BuildCancellationProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        var request = new FullPipelineRequest("cancel");

        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            mediator.SendAsync<FullPipelineRequest, string>(request, cts.Token).AsTask());
    }

    [Fact]
    public async Task FullPipeline_CacheSecondCallDifferentKey_DoesNotUseCachedValue()
    {
        PipelineLog.Clear();

        ServiceProvider provider = BuildCachingProvider();
        IMediator mediator = provider.GetRequiredService<IMediator>();
        CacheOnlyHandler.CallCount = 0;

        await mediator.SendAsync<CacheOnlyRequest, string>(new CacheOnlyRequest("key_a"));
        await mediator.SendAsync<CacheOnlyRequest, string>(new CacheOnlyRequest("key_b"));

        Assert.Equal(2, CacheOnlyHandler.CallCount);
    }

    private static ServiceProvider BuildNoExceptionPipelineProvider(bool unauthenticated = false)
    {
        var services = new ServiceCollection();

        services.AddXMediator();
        services.AddXRequestHandler<FullPipelineRequest, string, FullPipelineHandler>();
        services.AddXCachingBehavior<FullPipelineRequest, string>();
        services.AddXAuthorizationBehavior<FullPipelineRequest, string>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));

        ClaimsPrincipal principal = unauthenticated
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity("test"));

        services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(principal));

        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildFullPipelineProvider(bool unauthenticated = false)
    {
        var services = new ServiceCollection();

        services.AddXMediator();

        services.AddSingleton(new HandlerOptions
        {
            BehaviorOrders =
            [
                new() { PipelineName = nameof(ExceptionBehavior<,>).Split('`')[0], Order = 0 },
                new() { PipelineName = nameof(CachingBehavior<,>).Split('`')[0], Order = 1 },
                new() { PipelineName = nameof(AuthorizationBehavior<,>).Split('`')[0], Order = 2 },
            ],
            PreBehaviorOrders =
            [
                new() { PipelineName = nameof(TestPreBehavior), Order = 0 },
            ],
            PostBehaviorOrders =
            [
                new() { PipelineName = nameof(TestPostBehavior), Order = 0 },
            ]
        });

        services.AddXRequestHandler<FullPipelineRequest, string, FullPipelineHandler>();
        services.AddXExceptionBehavior<FullPipelineRequest, string>();
        services.AddXCachingBehavior<FullPipelineRequest, string>();
        services.AddXAuthorizationBehavior<FullPipelineRequest, string>();
        services.AddXRequestHandlerException<FullPipelineRequest, string, TestExceptionHandler>();
        services.AddXPipelinePreBehavior<FullPipelineRequest, TestPreBehavior>();
        services.AddXPipelinePostBehavior<FullPipelineRequest, string, TestPostBehavior>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));

        ClaimsPrincipal principal = unauthenticated
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity("test"));

        services.AddSingleton<IPipelinePrincipalAccessor>(new TestPrincipalAccessor(principal));

        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildCachingProvider()
    {
        var services = new ServiceCollection();

        services.AddXMediator();
        services.AddXRequestHandler<CacheOnlyRequest, string, CacheOnlyHandler>();
        services.AddXCachingBehavior<CacheOnlyRequest, string>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
        services.AddSingleton(new HandlerOptions
        {
            BehaviorOrders =
            [
                new() { PipelineName = nameof(CachingBehavior<,>).Split('`')[0], Order = 0 },
            ],
            PreBehaviorOrders = [],
            PostBehaviorOrders = []
        });

        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildCancellationProvider()
    {
        var services = new ServiceCollection();

        services.AddXMediator();
        services.AddXRequestHandler<FullPipelineRequest, string, CancellationHandler>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
        services.AddSingleton<IPipelinePrincipalAccessor>(
            new TestPrincipalAccessor(new ClaimsPrincipal(new ClaimsIdentity("test"))));

        return services.BuildServiceProvider();
    }
}

public sealed record FullPipelineRequest(string Value) : IRequest<string>, IAuthorizedRequest, ICacheableRequest
{
    public IReadOnlyCollection<string> RequiredRoles => [];

    public string CacheKey => $"pipeline:{Value}";

    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(5);
}

public sealed record CacheOnlyRequest(string CacheKey) : IRequest<string>, ICacheableRequest
{
    public TimeSpan AbsoluteExpirationRelativeToNow => TimeSpan.FromMinutes(5);
}

public sealed class FullPipelineHandler : IRequestHandler<FullPipelineRequest, string>
{
    public static int CallCount;

    public ValueTask<string> HandleAsync(FullPipelineRequest request, CancellationToken ct)
    {
        if (request.Value == "throw")
        {
            throw new InvalidOperationException("handler_failure");
        }

        CallCount++;
        PipelineLog.Log("HANDLER");
        return ValueTask.FromResult($"Handler:{request.Value}");
    }
}

[ExcludeFromRegistration] // registered by hand by BuildCancellationProvider; FullPipelineHandler is the generated handler of FullPipelineRequest
public sealed class CancellationHandler : IRequestHandler<FullPipelineRequest, string>
{
    public ValueTask<string> HandleAsync(FullPipelineRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult("ok");
    }
}

public sealed class CacheOnlyHandler : IRequestHandler<CacheOnlyRequest, string>
{
    public static int CallCount;

    public ValueTask<string> HandleAsync(CacheOnlyRequest request, CancellationToken ct)
    {
        CallCount++;
        return ValueTask.FromResult($"Handler:{request.CacheKey}");
    }
}

public sealed class TestExceptionHandler : IRequestHandlerException<FullPipelineRequest, string>
{
    public ValueTask<string> HandleAsync(FullPipelineRequest request, Exception exception, CancellationToken ct)
    {
        PipelineLog.Log("EXCEPTION_HANDLER");
        return ValueTask.FromResult("HANDLED_BY_EXCEPTION_HANDLER");
    }
}

public sealed class TestPreBehavior : IPipelinePreBehavior<FullPipelineRequest>
{
    public ValueTask HandleAsync(FullPipelineRequest request, CancellationToken ct)
    {
        PipelineLog.Log("PRE");
        return ValueTask.CompletedTask;
    }
}

public sealed class TestPostBehavior : IPipelinePostBehavior<FullPipelineRequest, string>
{
    public ValueTask<string> HandleAsync(FullPipelineRequest request, string response, CancellationToken ct)
    {
        PipelineLog.Log("POST");
        return ValueTask.FromResult($"{response}|POST");
    }
}

public sealed class TestPrincipalAccessor : IPipelinePrincipalAccessor
{
    public ClaimsPrincipal? Principal { get; }
    public TestPrincipalAccessor(ClaimsPrincipal? principal) => Principal = principal;
}

public static class PipelineLog
{
    private static readonly List<string> _entries = new();

    public static void Clear() => _entries.Clear();

    public static void Log(string value) => _entries.Add(value);

    public static IReadOnlyList<string> Entries => _entries;
}
