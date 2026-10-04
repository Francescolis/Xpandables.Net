/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Pins what the mediator's fast paths keep: the request scope flowed by default or not at all, the pipeline shape of
/// one container never used for another, the order of behaviors whatever types a factory returns, and a chain whose
/// links can be called more than once.
/// </summary>
public sealed class MediatorFastPathTests
{
	[Fact]
	public void FlowRequestScope_IsOnByDefault() => Assert.True(HandlerOptions.Default.FlowRequestScope);

	[Fact]
	public async Task FlowRequestScope_Off_TheHandlerRunsWithoutTheScope()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
			services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.False(await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<ScopeProbeRequest, bool>(new ScopeProbeRequest()));
	}

	[Fact]
	public async Task FlowRequestScope_Off_ASendWithoutBehaviorAllocatesNothing()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
			services.AddXRequestHandler<SyncQuery, int, SyncQueryHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
		var query = new SyncQuery();

		// Two sends first: the container compiles its accessor for the handler on the second resolution.
		_ = await mediator.SendAsync<SyncQuery, int>(query);
		_ = await mediator.SendAsync<SyncQuery, int>(query);

		long before = GC.GetAllocatedBytesForCurrentThread();
		ValueTask<int> pending = mediator.SendAsync<SyncQuery, int>(query);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.Equal(42, await pending);
		Assert.Equal(0, allocated);
	}

	[Fact]
	public async Task FlowRequestScope_Off_AStreamIsTheHandlersSequenceWithoutTheScope()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
			services.AddXStreamRequestHandler<ScopedStreamRequest, bool, ScopedStreamHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		List<bool> sawScope = [];
		await foreach (bool seen in scope.ServiceProvider.GetRequiredService<IMediator>()
			.CreateStreamAsync<ScopedStreamRequest, bool>(new ScopedStreamRequest()))
		{
			sawScope.Add(seen);
		}

		Assert.Equal([false, false], sawScope);
	}

	[Fact]
	public async Task AScopedStream_EntersTheScopeForEachStep_AndLeavesTheConsumersValue()
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXStreamRequestHandler<ScopedStreamRequest, bool, ScopedStreamHandler>());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		List<bool> sawScope = [];
		await foreach (bool seen in scope.ServiceProvider.GetRequiredService<IMediator>()
			.CreateStreamAsync<ScopedStreamRequest, bool>(new ScopedStreamRequest()))
		{
			sawScope.Add(seen);
			Assert.Null(RequestScopeAccessor.Current);
		}

		Assert.Equal([true, true], sawScope);
	}

	[Fact]
	public async Task TwoContainers_WithDifferentBehaviors_AreNotMixed()
	{
		await using ServiceProvider withBehavior = Build(services =>
		{
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N1>>();
		});
		await using ServiceProvider without = Build(services => services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>());

		Assert.Equal("handler|N1", await SendShapeAsync(withBehavior));
		Assert.Equal("handler", await SendShapeAsync(without));
		Assert.Equal("handler|N1", await SendShapeAsync(withBehavior));
	}

	[Fact]
	public async Task Behaviors_FromAFactoryReturningAnotherTypeEachTime_AreOrderedByTheirOwnTypes()
	{
		int calls = 0;
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with
			{
				BehaviorOrders =
				[
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N1>), Order = 0 },
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N2>), Order = 1 },
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N3>), Order = 2 }
				]
			});
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddTransient<IPipelineBehavior<ShapeQuery, string>>(_ =>
				Interlocked.Increment(ref calls) % 2 == 1 ? new Tagging<ShapeQuery, N1>() : new Tagging<ShapeQuery, N3>());
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N2>>();
		});

		// The factory alternates N1 (order 0) and N3 (order 2) around N2 (order 1): the first request keeps the
		// registration order, the second reverses it, so an order cached from the first would be wrong for the second.
		// The outermost behavior appends last.
		Assert.Equal("handler|N2|N1", await SendShapeAsync(provider));
		Assert.Equal("handler|N3|N2", await SendShapeAsync(provider));
		Assert.Equal("handler|N2|N1", await SendShapeAsync(provider));
	}

	[Fact]
	public async Task ABehaviorCallingNextTwice_RunsTheRestOfTheChainTwice()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddXPipelineBehavior<ShapeQuery, string, Retrying>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N1>>();
		});

		Assert.Equal("handler|N1+handler|N1", await SendShapeAsync(provider));
	}

	[Fact]
	public async Task MoreThanEightBehaviors_AllRunInRegistrationOrder()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N1>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N2>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N3>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N4>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N5>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N6>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N7>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N8>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N9>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N10>>();
		});

		// The first registered behavior is the outermost: it appends last.
		Assert.Equal("handler|N10|N9|N8|N7|N6|N5|N4|N3|N2|N1", await SendShapeAsync(provider));
	}

	[Fact]
	public async Task AVoidRequestWithBehaviors_RunsThemInOrder()
	{
		var log = new List<string>();
		await using ServiceProvider provider = Build(services =>
		{
			services.AddSingleton(log);
			services.AddXRequestHandler<ShapeCommand, ShapeCommandHandler>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N1>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N2>>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync(new ShapeCommand());

		Assert.Equal(["N1", "N2", "handler"], log);
	}

	private static async Task<string> SendShapeAsync(ServiceProvider provider)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<ShapeQuery, string>(new ShapeQuery());
	}

	private static ServiceProvider Build(Action<IServiceCollection> configure)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		configure(services);
		return services.BuildServiceProvider();
	}
}

public sealed record ShapeQuery : IRequest<string>;

public sealed class ShapeQueryHandler : IRequestHandler<ShapeQuery, string>
{
	public ValueTask<string> HandleAsync(ShapeQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("handler");
}

public sealed record ShapeCommand : IRequest;

public sealed class ShapeCommandHandler(List<string> log) : IRequestHandler<ShapeCommand>
{
	public ValueTask HandleAsync(ShapeCommand request, CancellationToken cancellationToken = default)
	{
		log.Add("handler");
		return default;
	}
}

public sealed class N1;
public sealed class N2;
public sealed class N3;
public sealed class N4;
public sealed class N5;
public sealed class N6;
public sealed class N7;
public sealed class N8;
public sealed class N9;
public sealed class N10;

/// <summary>Appends its marker's name to the response of the rest of the chain.</summary>
public sealed class Tagging<TRequest, TMarker> : IPipelineBehavior<TRequest, string>
	where TRequest : class, IRequest<string>
{
	public async ValueTask<string> HandleAsync(TRequest context, RequestHandler<string> nextHandler, CancellationToken cancellationToken) =>
		$"{await nextHandler().ConfigureAwait(false)}|{typeof(TMarker).Name}";
}

/// <summary>Calls the rest of the chain twice, as a retry does.</summary>
public sealed class Retrying : IPipelineBehavior<ShapeQuery, string>
{
	public async ValueTask<string> HandleAsync(ShapeQuery context, RequestHandler<string> nextHandler, CancellationToken cancellationToken)
	{
		string first = await nextHandler().ConfigureAwait(false);
		string second = await nextHandler().ConfigureAwait(false);
		return $"{first}+{second}";
	}
}

public sealed class LoggingVoid<TMarker>(List<string> log) : IPipelineBehavior<ShapeCommand>
{
	public ValueTask HandleAsync(ShapeCommand context, RequestHandler nextHandler, CancellationToken cancellationToken)
	{
		log.Add(typeof(TMarker).Name);
		return nextHandler();
	}
}

public sealed record ScopedStreamRequest : IStreamRequest<bool>;

public sealed class ScopedStreamHandler : IStreamRequestHandler<ScopedStreamRequest, bool>
{
	public async IAsyncEnumerable<bool> HandleAsync(ScopedStreamRequest request,
		[Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		yield return RequestScopeAccessor.Current is not null;
		await Task.Yield();
		yield return RequestScopeAccessor.Current is not null;
	}
}
