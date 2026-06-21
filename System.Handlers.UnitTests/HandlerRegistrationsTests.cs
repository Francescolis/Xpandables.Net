
using Handlers.Generated;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.UnitTests;

public sealed class HandlerRegistrationsTests
{
	[Fact]
	public async Task Pipeline_Order_Should_Respect_HandlerOptionsAsync()
	{
		// Arrange
		ServiceProvider provider = TestServiceProvider.Build();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		TestExecutionLog.Clear();

		// Act
		string result = await mediator.SendAsync(new Ping("Hello"));

		// Assert résultat fonctionnel
		Assert.Equal("Handler:Hello|A|B|POST", result);

		// Assert ordre d'exécution exact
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
public sealed class PreLogBehavior : IPipelinePreBehavior<Ping, string>
{
	public ValueTask<string> HandleAsync(Ping request, CancellationToken ct)
	{
		TestExecutionLog.Log("PRE");
		return ValueTask.FromResult<string>(null!);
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

		// ✅ code généré
		services.AddXHandlersGenerated();

		return services.BuildServiceProvider();
	}
}
