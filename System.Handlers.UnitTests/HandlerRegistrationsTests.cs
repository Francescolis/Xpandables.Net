
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.UnitTests;

public sealed class HandlerRegistrationsTests
{
	[Fact]
	public async Task Pipeline_Order_Should_Respect_HandlerOptionsAsync()
	{
		ServiceProvider provider = TestServiceProvider.Build();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		TestExecutionLog.Clear();

		string result = await mediator.SendAsync<Ping, string>(new Ping("Hello"));

		Assert.Equal("Handler:Hello|A|B|POST", result);

		Assert.Equal(
		[
			"PRE",
			"B_BEFORE",
			"A_BEFORE",
			"HANDLER",
			"A_AFTER",
			"B_AFTER",
			"POST"
		], TestExecutionLog.Entries);
	}

	[Fact]
	public async Task Pipeline_WithoutBehaviors_ExecutesHandlerDirectly()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<Ping, string, PingHandler>();
		ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();
		TestExecutionLog.Clear();

		string result = await mediator.SendAsync<Ping, string>(new Ping("direct"));

		Assert.Equal("Handler:direct", result);
		Assert.Equal(["HANDLER"], TestExecutionLog.Entries);
	}

	[Fact]
	public async Task Pipeline_WithExceptionHandler_HandlesExceptionFromHandler()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<Ping, string, ThrowingPingHandler>();
		services.AddXExceptionBehavior();
		services.AddXRequestHandlerException<Ping, string, PingExceptionHandler>();
		ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		string result = await mediator.SendAsync<Ping, string>(new Ping("fail"));

		Assert.Equal("EXCEPTION", result);
	}

	[Fact]
	public async Task Pipeline_WithCaching_CachesResultAndReturnsCachedOnSecondCall()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandler<CacheablePing, string, CacheablePingHandler>();
		services.AddXCachingBehavior();
		services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
		ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();
		CacheablePingHandler.CallCount = 0;

		string first = await mediator.SendAsync<CacheablePing, string>(new CacheablePing("cached"));
		string second = await mediator.SendAsync<CacheablePing, string>(new CacheablePing("cached"));

		Assert.Equal("Handled:cached", first);
		Assert.Equal("Handled:cached", second);
		Assert.Equal(1, CacheablePingHandler.CallCount);
	}

	[Fact]
	public void ReflectionRegistration_RegistersAllServices()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXRequestHandlers(typeof(HandlerRegistrationsTests).Assembly);

		Assert.Contains(services, d => d.ServiceType == typeof(IRequestHandler<Ping, string>));
	}
}

public sealed class BehaviorA : IPipelineBehavior<Ping, string>
{
	public async ValueTask<string> HandleAsync(
		Ping request,
		RequestHandler<string> next,
		CancellationToken ct)
	{
		TestExecutionLog.Log("A_BEFORE");

		var result = await next();

		TestExecutionLog.Log("A_AFTER");

		return result + "|A";
	}
}

public sealed class BehaviorB : IPipelineBehavior<Ping, string>
{
	public async ValueTask<string> HandleAsync(
		Ping request,
		RequestHandler<string> next,
		CancellationToken ct)
	{
		TestExecutionLog.Log("B_BEFORE");

		var result = await next();

		TestExecutionLog.Log("B_AFTER");

		return result + "|B";
	}
}


public sealed class PostBehavior : IPipelinePostBehavior<Ping, string>
{
	public ValueTask<string> HandleAsync(
		Ping request,
		string response,
		CancellationToken ct)
	{
		TestExecutionLog.Log("POST");
		return ValueTask.FromResult(response + "|POST");
	}
}


public sealed class PingExceptionHandler
	: IRequestHandlerException<Ping, string>
{
	public ValueTask<string> HandleAsync(
		Ping request,
		Exception exception,
		CancellationToken ct)
	{
		return ValueTask.FromResult("EXCEPTION");
	}
}
public sealed class PreLogBehavior : IPipelinePreBehavior<Ping>
{
	public ValueTask HandleAsync(Ping request, CancellationToken ct)
	{
		TestExecutionLog.Log("PRE");
		return ValueTask.CompletedTask;
	}
}

public static class TestExecutionLog
{
	private static readonly List<string> _entries = new();

	public static void Clear() => _entries.Clear();

	public static void Log(string value) => _entries.Add(value);

	public static IReadOnlyList<string> Entries => _entries;
}

public sealed record Ping(string Message) : IRequest<string>;

public sealed class PingHandler : IRequestHandler<Ping, string>
{
	public ValueTask<string> HandleAsync(Ping request, CancellationToken ct)
	{
		TestExecutionLog.Log("HANDLER");
		return ValueTask.FromResult($"Handler:{request.Message}");
	}
}

public sealed class ThrowingPingHandler : IRequestHandler<Ping, string>
{
	public ValueTask<string> HandleAsync(Ping request, CancellationToken ct)
		=> throw new InvalidOperationException("handler_failed");
}

public sealed record CacheablePing(string Message) : IRequest<string>, ICacheableRequest
{
	public string CacheKey => $"ping:{Message}";
}

public sealed class CacheablePingHandler : IRequestHandler<CacheablePing, string>
{
	public static int CallCount;

	public ValueTask<string> HandleAsync(CacheablePing request, CancellationToken ct)
	{
		CallCount++;
		return ValueTask.FromResult($"Handled:{request.Message}");
	}
}

public static class TestServiceProvider
{
	public static ServiceProvider Build()
	{
		var services = new ServiceCollection();

		services.AddXMediator();

		services.AddSingleton(new HandlerOptions
		{
			BehaviorOrders =
			[
				new() { PipelineName = nameof(BehaviorB), Order = 0 },
				new() { PipelineName = nameof(BehaviorA), Order = 1 }
			],

			PreBehaviorOrders =
			[
				new() { PipelineName = nameof(PreLogBehavior), Order = 0 }
			],

			PostBehaviorOrders =
			[
				new() { PipelineName = nameof(PostBehavior), Order = 0 }
			]
		});

		services.AddXRequestHandler<Ping, string, PingHandler>();
		services.AddXPipelineBehavior<Ping, string, BehaviorB>();
		services.AddXPipelineBehavior<Ping, string, BehaviorA>();
		services.AddXPipelinePreBehavior<Ping, PreLogBehavior>();
		services.AddXPipelinePostBehavior<Ping, string, PostBehavior>();
		services.AddXRequestHandlerException<Ping, string, PingExceptionHandler>();

		return services.BuildServiceProvider();
	}
}
