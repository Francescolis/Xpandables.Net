using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class RequestPipelineCacheTests
{
    [Fact]
    public async Task Pipeline_WithoutBehaviors_ExecutesHandlerDirectly()
    {
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("direct"));

        Assert.Equal("Handler:direct", result);
    }

    [Fact]
    public async Task Pipeline_WithBehaviors_ExecutesInOrder()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders =
                [
                    new() { PipelineName = nameof(FirstBehavior), Order = 0 },
                    new() { PipelineName = nameof(SecondBehavior), Order = 1 },
                ],
                PreBehaviorOrders = [],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, FirstBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, SecondBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("order"));

        Assert.Equal("Handler:order|Second|First", result);
    }

    [Fact]
    public async Task Pipeline_WithPreBehavior_ExecutesBeforeHandler()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [],
                PreBehaviorOrders =
                [
                    new() { PipelineName = nameof(PreLogBehavior), Order = 0 },
                ],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelinePreBehavior<PipelineRequest, PreLogBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("pre"));

        Assert.Contains("PRE_EXECUTED", PipelineExecutionLog.Entries);
        Assert.Contains("HANDLER", PipelineExecutionLog.Entries);
        Assert.Equal(0, PipelineExecutionLog.Entries.ToList().IndexOf("PRE_EXECUTED"));
        Assert.True(PipelineExecutionLog.Entries.ToList().IndexOf("PRE_EXECUTED") < PipelineExecutionLog.Entries.ToList().IndexOf("HANDLER"));
    }

    [Fact]
    public async Task Pipeline_WithPostBehavior_ExecutesAfterHandler()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [],
                PreBehaviorOrders = [],
                PostBehaviorOrders =
                [
                    new() { PipelineName = nameof(PostLogBehavior), Order = 0 },
                ]
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelinePostBehavior<PipelineRequest, string, PostLogBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("post"));

        Assert.Equal("Handler:post|POST_MODIFIED", result);
    }

    [Fact]
    public async Task Pipeline_WithPreBehavior_CanModifyRequest()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [],
                PreBehaviorOrders =
                [
                    new() { PipelineName = nameof(PreModifyBehavior), Order = 0 },
                ],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineMutableRequest, string, PipelineMutableHandler>();
            cfg.AddXPipelinePreBehavior<PipelineMutableRequest, PreModifyBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineMutableRequest, string>(new PipelineMutableRequest("original"));

        Assert.Equal("Handler:original", result);
        Assert.Contains("PRE_MODIFIED", PipelineExecutionLog.Entries);
    }

    [Fact]
    public async Task Pipeline_WithPostBehavior_CanModifyResponse()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [],
                PreBehaviorOrders = [],
                PostBehaviorOrders =
                [
                    new() { PipelineName = nameof(PostAppendBehavior), Order = 0 },
                ]
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelinePostBehavior<PipelineRequest, string, PostAppendBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("modify"));

        Assert.Equal("Handler:modify|+appended", result);
    }

    [Fact]
    public async Task Pipeline_DefaultOptions_HasBuiltInBehaviorOrderPreserved()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("default"));

        Assert.Equal("Handler:default", result);
    }

    [Fact]
    public async Task Pipeline_WithUnorderedBehaviors_PreservesRegistrationOrder()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [],
                PreBehaviorOrders = [],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, FirstBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, SecondBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, ThirdBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("tie"));

        // First is registered first, so it wraps outermost and appends last.
        Assert.Equal("Handler:tie|Third|Second|First", result);
    }

    [Fact]
    public async Task Pipeline_WithPartiallyOrderedBehaviors_KeepsRegistrationOrderForTheRest()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                BehaviorOrders = [new() { PipelineName = nameof(SecondBehavior), Order = 0 }],
                PreBehaviorOrders = [],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, FirstBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, SecondBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, ThirdBehavior>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("partial"));

        // Second is ordered outermost; First and Third are unconfigured and keep registration order.
        Assert.Equal("Handler:partial|Third|First|Second", result);
    }

    [Fact]
    public async Task Pipeline_WithGenericBehavior_MatchesOrderByNameWithoutArity()
    {
        PipelineExecutionLog.Clear();
        ServiceProvider provider = BuildServiceProvider(cfg =>
        {
            cfg.AddXMediator();
            cfg.AddSingleton(new HandlerOptions
            {
                // The runtime type is "GenericBehavior`2"; the configured name has no arity suffix.
                BehaviorOrders = [new() { PipelineName = "GenericBehavior", Order = 0 }],
                PreBehaviorOrders = [],
                PostBehaviorOrders = []
            });
            cfg.AddXRequestHandler<PipelineRequest, string, PipelineHandler>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, FirstBehavior>();
            cfg.AddXPipelineBehavior<PipelineRequest, string, GenericBehavior<PipelineRequest, string>>();
        });
        IMediator mediator = provider.GetRequiredService<IMediator>();

        string result = await mediator.SendAsync<PipelineRequest, string>(new PipelineRequest("generic"));

        Assert.Equal("Handler:generic|First|Generic", result);
    }

    private static ServiceProvider BuildServiceProvider(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        configure(services);
        return services.BuildServiceProvider();
    }
}

public sealed record PipelineRequest(string Message) : IRequest<string>;

public sealed record PipelineMutableRequest(string Message) : IRequest<string>
{
    public string? ModifiedBy { get; set; }
}

public sealed class PipelineHandler : IRequestHandler<PipelineRequest, string>
{
    public ValueTask<string> HandleAsync(PipelineRequest request, CancellationToken ct)
    {
        PipelineExecutionLog.Log("HANDLER");
        return ValueTask.FromResult($"Handler:{request.Message}");
    }
}

public sealed class PipelineMutableHandler : IRequestHandler<PipelineMutableRequest, string>
{
    public ValueTask<string> HandleAsync(PipelineMutableRequest request, CancellationToken ct)
    {
        PipelineExecutionLog.Log("HANDLER");
        return ValueTask.FromResult($"Handler:{request.Message}");
    }
}

public sealed class FirstBehavior : IPipelineBehavior<PipelineRequest, string>
{
    public async ValueTask<string> HandleAsync(PipelineRequest request, RequestHandler<string> next, CancellationToken ct)
    {
        string result = await next();
        return result + "|First";
    }
}

public sealed class SecondBehavior : IPipelineBehavior<PipelineRequest, string>
{
    public async ValueTask<string> HandleAsync(PipelineRequest request, RequestHandler<string> next, CancellationToken ct)
    {
        string result = await next();
        return result + "|Second";
    }
}

public sealed class ThirdBehavior : IPipelineBehavior<PipelineRequest, string>
{
    public async ValueTask<string> HandleAsync(PipelineRequest request, RequestHandler<string> next, CancellationToken ct)
    {
        string result = await next();
        return result + "|Third";
    }
}

public sealed class GenericBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
{
    public async ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken ct)
    {
        TResponse result = await next();
        return result is string text ? (TResponse)(object)(text + "|Generic") : result;
    }
}

public sealed class PreLogBehavior : IPipelinePreBehavior<PipelineRequest>
{
    public ValueTask HandleAsync(PipelineRequest request, CancellationToken ct)
    {
        PipelineExecutionLog.Log("PRE_EXECUTED");
        return ValueTask.CompletedTask;
    }
}

public sealed class PreModifyBehavior : IPipelinePreBehavior<PipelineMutableRequest>
{
    public ValueTask HandleAsync(PipelineMutableRequest request, CancellationToken ct)
    {
        request.ModifiedBy = "PreModifyBehavior";
        PipelineExecutionLog.Log("PRE_MODIFIED");
        return ValueTask.CompletedTask;
    }
}

public sealed class PostLogBehavior : IPipelinePostBehavior<PipelineRequest, string>
{
    public ValueTask<string> HandleAsync(PipelineRequest request, string response, CancellationToken ct)
        => ValueTask.FromResult($"{response}|POST_MODIFIED");
}

public sealed class PostAppendBehavior : IPipelinePostBehavior<PipelineRequest, string>
{
    public ValueTask<string> HandleAsync(PipelineRequest request, string response, CancellationToken ct)
        => ValueTask.FromResult($"{response}|+appended");
}

public static class PipelineExecutionLog
{
    private static readonly List<string> _entries = new();

    public static void Clear() => _entries.Clear();

    public static void Log(string value) => _entries.Add(value);

    public static IReadOnlyList<string> Entries => _entries;
}
