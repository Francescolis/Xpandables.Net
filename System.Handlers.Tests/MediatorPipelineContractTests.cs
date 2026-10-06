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
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// Pins the contract the mediator keeps on its fast paths: failures through the task whatever the scope, the caller's
/// ambient value back after a send that completes synchronously or not, the stream tokens, the options' effect on
/// every form of dispatch, the void chain, the exception pass-through, concurrent first requests and many pipeline kinds.
/// </summary>
/// <remarks>Ordered by <see cref="TaskCompletionSource"/> gates, never by delays.</remarks>
public sealed class MediatorPipelineContractTests
{
	private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AMissingHandler_IsReportedThroughTheTask_WhetherTheScopeIsEnteredOrNot(bool flowRequestScope)
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXHandlerOptions(options => options with { FlowRequestScope = flowRequestScope }));
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		ValueTask<string> pending = default;
		Assert.Null(Record.Exception(() => pending = mediator.SendAsync<ShapeQuery, string>(new ShapeQuery())));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
	}

	[Fact]
	public async Task AMissingHandler_InANestedDispatch_IsReportedThroughTheTask()
	{
		await using ServiceProvider provider = Build(_ => { });
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		using (RequestScopeAccessor.BeginScope(scope.ServiceProvider))
		{
			ValueTask<string> pending = default;
			Assert.Null(Record.Exception(() => pending = mediator.SendAsync<ShapeQuery, string>(new ShapeQuery())));
			_ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
		}
	}

	[Fact]
	public async Task AScopedSendThatCompletesAsynchronously_LeavesTheCallersValue_BeforeAndAfterTheAwait()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using ServiceProvider provider = Build(services =>
		{
			services.AddSingleton(gate);
			services.AddXRequestHandler<GatedQuery, bool, GatedQueryHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		ValueTask<bool> pending = mediator.SendAsync<GatedQuery, bool>(new GatedQuery());
		Assert.Null(RequestScopeAccessor.Current);

		gate.SetResult();
		Assert.True(await pending.AsTask().WaitAsync(s_timeout));
		Assert.Null(RequestScopeAccessor.Current);
	}

	[Fact]
	public async Task AScopedSendThatCompletesAsynchronously_DoesNotRunAContinuationThatSkipsTheContextInTheScope()
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using ServiceProvider provider = Build(services =>
		{
			services.AddSingleton(gate);
			services.AddXRequestHandler<GatedQuery, bool, GatedQueryHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		ValueTask<bool> pending = mediator.SendAsync<GatedQuery, bool>(new GatedQuery());
		var observed = new TaskCompletionSource<IServiceProvider?>(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable xUnit1030 // the continuation observed is one that runs without the test's context
		pending.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(() => observed.SetResult(RequestScopeAccessor.Current));
#pragma warning restore xUnit1030

		gate.SetResult();

		Assert.Null(await observed.Task.WaitAsync(s_timeout));
	}

	[Fact]
	public async Task AFaultedScopedSend_LeavesTheCallersValue()
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXRequestHandler<FailingQuery, int, FailingQueryHandler>());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		ValueTask<int> pending = mediator.SendAsync<FailingQuery, int>(new FailingQuery());
		Assert.Null(RequestScopeAccessor.Current);
		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
		Assert.Null(RequestScopeAccessor.Current);
	}

	[Fact]
	public async Task ACallerWithAnotherProviderAmbient_FindsItAgain_AndTheHandlerSeesTheMediatorsOwn()
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXRequestHandler<ScopeIdentityQuery, IServiceProvider?, ScopeIdentityHandler>());
		await using AsyncServiceScope outer = provider.CreateAsyncScope();
		await using AsyncServiceScope inner = provider.CreateAsyncScope();
		IMediator mediator = inner.ServiceProvider.GetRequiredService<IMediator>();

		using (RequestScopeAccessor.BeginScope(outer.ServiceProvider))
		{
			ValueTask<IServiceProvider?> pending = mediator.SendAsync<ScopeIdentityQuery, IServiceProvider?>(new ScopeIdentityQuery());
			Assert.Same(outer.ServiceProvider, RequestScopeAccessor.Current);
			Assert.Same(inner.ServiceProvider, await pending);
			Assert.Same(outer.ServiceProvider, RequestScopeAccessor.Current);
		}
	}

	[Fact]
	public async Task StreamTokens_TheRequestsOrTheEnumerations_EachCancelTheEnumeration()
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXStreamRequestHandler<EndlessStreamRequest, int, EndlessStreamHandler>());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		using (CancellationTokenSource request = new())
		{
			await request.CancelAsync();
			_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
				CountAsync(mediator.CreateStreamAsync<EndlessStreamRequest, int>(new EndlessStreamRequest(), request.Token), CancellationToken.None));
		}

		using (CancellationTokenSource request = new())
		using (CancellationTokenSource enumeration = new())
		{
			await enumeration.CancelAsync();
			_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
				CountAsync(mediator.CreateStreamAsync<EndlessStreamRequest, int>(new EndlessStreamRequest(), request.Token), enumeration.Token));
		}

		using (CancellationTokenSource both = new())
		{
			await both.CancelAsync();
			_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
				CountAsync(mediator.CreateStreamAsync<EndlessStreamRequest, int>(new EndlessStreamRequest(), both.Token), both.Token));
		}
	}

	[Fact]
	public async Task AScopedStreamEnumerator_DisposedTwice_DoesNotThrow()
	{
		await using ServiceProvider provider = Build(services =>
			services.AddXStreamRequestHandler<ScopedStreamRequest, bool, ScopedStreamHandler>());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		using CancellationTokenSource request = new();
		using CancellationTokenSource enumeration = new();

		IAsyncEnumerator<bool> enumerator = scope.ServiceProvider.GetRequiredService<IMediator>()
			.CreateStreamAsync<ScopedStreamRequest, bool>(new ScopedStreamRequest(), request.Token)
			.GetAsyncEnumerator(enumeration.Token);
		Assert.True(await enumerator.MoveNextAsync());

		await enumerator.DisposeAsync();
		Assert.Null(await Record.ExceptionAsync(() => enumerator.DisposeAsync().AsTask()));
	}

	[Fact]
	public async Task FlowRequestScope_Off_EveryFormOfDispatch_RunsWithoutTheScope()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
			services.AddXRequestHandler<ScopeProbeRequest, bool, ScopeProbeHandler>();
			services.AddXStreamRequestHandler<ScopedStreamRequest, bool, ScopedStreamHandler>();
			services.AddXStreamPagedRequestHandler<ScopedPagedRequest, bool, ScopedPagedHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		Assert.False(await mediator.SendAsync(new ScopeProbeRequest()));
		Assert.Equal([false, false], await ToListAsync(mediator.CreateStreamAsync(new ScopedStreamRequest())));
		Assert.Equal([false, false], await ToListAsync(mediator.CreateStreamPagedAsync<ScopedPagedRequest, bool>(new ScopedPagedRequest())));
		Assert.Equal([false, false], await ToListAsync(mediator.CreateStreamPagedAsync(new ScopedPagedRequest())));
	}

	[Fact]
	public async Task AVoidRequestWithMoreThanEightBehaviorsAndARetry_RunsTheChainInOrder()
	{
		var log = new List<string>();
		await using ServiceProvider provider = Build(services =>
		{
			services.AddSingleton(log);
			services.AddXRequestHandler<ShapeCommand, ShapeCommandHandler>();
			services.AddXPipelineBehavior<ShapeCommand, RetryingVoid>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N1>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N2>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N3>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N4>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N5>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N6>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N7>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N8>>();
			services.AddXPipelineBehavior<ShapeCommand, LoggingVoid<N9>>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync(new ShapeCommand());

		string[] once = ["N1", "N2", "N3", "N4", "N5", "N6", "N7", "N8", "N9", "handler"];
		Assert.Equal([.. once, .. once], log);
	}

	[Fact]
	public async Task ExceptionBehaviorWithoutAHandler_LetsTheOriginalExceptionThrough()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXRequestHandler<FailingQuery, int, FailingQueryHandler>();
			services.AddXExceptionBehavior<FailingQuery, int>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<FailingQuery, int>(new FailingQuery()));

		Assert.Same(FailingQueryHandler.Failure, exception);
	}

	[Fact]
	public void ExceptionBehavior_CalledWithoutANextStep_ThrowsAtTheCall()
	{
		var behavior = new ExceptionBehavior<FailingQuery, int>();

		_ = Assert.Throws<ArgumentNullException>(() => behavior.HandleAsync(new FailingQuery(), null!));
	}

	[Fact]
	public async Task ConcurrentFirstRequests_AllRunTheirBehaviorsInOrder()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with
			{
				BehaviorOrders =
				[
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N3>), Order = 0 },
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N1>), Order = 1 },
					new() { BehaviorType = typeof(Tagging<ShapeQuery, N2>), Order = 2 }
				]
			});
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N1>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N2>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N3>>();
		});

		string[] results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(async () =>
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			return await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<ShapeQuery, string>(new ShapeQuery());
		})));

		Assert.All(results, result => Assert.Equal("handler|N2|N1|N3", result));
	}

	[Fact]
	public async Task ManyPipelineKindsInOneContainer_EachKeepsItsOwnShape()
	{
		await using ServiceProvider provider = Build(services =>
		{
			Register<N1>(services);
			Register<N2>(services);
			Register<N3>(services);
			Register<N4>(services);
			Register<N5>(services);
			Register<N6>(services);
			Register<N7>(services);
			Register<N8>(services);
			Register<N9>(services);
			Register<N10>(services);
			Register<string>(services);
			Register<int>(services);
			Register<long>(services);
			Register<short>(services);
			Register<byte>(services);
			Register<bool>(services);
			Register<char>(services);
			Register<double>(services);
			Register<float>(services);
			Register<decimal>(services);
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		for (int round = 0; round < 2; round++)
		{
			Assert.Equal("N1|N1", await mediator.SendAsync<KindQuery<N1>, string>(new KindQuery<N1>()));
			Assert.Equal("N10|N10", await mediator.SendAsync<KindQuery<N10>, string>(new KindQuery<N10>()));
			Assert.Equal("Decimal|Decimal", await mediator.SendAsync<KindQuery<decimal>, string>(new KindQuery<decimal>()));
			Assert.Equal("String|String", await mediator.SendAsync<KindQuery<string>, string>(new KindQuery<string>()));
		}

		static void Register<TMarker>(IServiceCollection services)
		{
			services.AddXRequestHandler<KindQuery<TMarker>, string, KindQueryHandler<TMarker>>();
			services.AddXPipelineBehavior<KindQuery<TMarker>, string, Tagging<KindQuery<TMarker>, TMarker>>();
		}
	}

	[Fact]
	public async Task UntypedDispatch_RunsTheBehaviorsInOrder_AndAnEmptyPipelineWithoutAllocating()
	{
		await using ServiceProvider provider = Build(services =>
		{
			services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
			services.AddXRequestHandler<ShapeQuery, string, ShapeQueryHandler>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N1>>();
			services.AddXPipelineBehavior<ShapeQuery, string, Tagging<ShapeQuery, N2>>();
			services.AddXRequestHandler<SyncQuery, int, SyncQueryHandler>();
		});
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

		Assert.Equal("handler|N2|N1", await mediator.SendAsync((IRequest<string>)new ShapeQuery()));

		IRequest<int> query = new SyncQuery();
		_ = await mediator.SendAsync(query);
		_ = await mediator.SendAsync(query);
		long before = GC.GetAllocatedBytesForCurrentThread();
		ValueTask<int> pending = mediator.SendAsync(query);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.Equal(42, await pending);
		Assert.Equal(0, allocated);
	}

	private static async Task<int> CountAsync(IAsyncEnumerable<int> items, CancellationToken cancellationToken)
	{
		int count = 0;
		await foreach (int _ in items.WithCancellation(cancellationToken))
		{
			count++;
		}

		return count;
	}

	private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> items)
	{
		List<T> list = [];
		await foreach (T item in items)
		{
			list.Add(item);
		}

		return list;
	}

	private static ServiceProvider Build(Action<IServiceCollection> configure)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		configure(services);
		return services.BuildServiceProvider();
	}
}

public sealed record GatedQuery : IRequest<bool>;

public sealed class GatedQueryHandler(TaskCompletionSource gate) : IRequestHandler<GatedQuery, bool>
{
	public async ValueTask<bool> HandleAsync(GatedQuery request, CancellationToken cancellationToken = default)
	{
		await gate.Task.ConfigureAwait(false);
		return RequestScopeAccessor.Current is not null;
	}
}

public sealed record FailingQuery : IRequest<int>;

public sealed class FailingQueryHandler : IRequestHandler<FailingQuery, int>
{
	public static readonly InvalidOperationException Failure = new("handler failed");

	public async ValueTask<int> HandleAsync(FailingQuery request, CancellationToken cancellationToken = default)
	{
		await Task.Yield();
		throw Failure;
	}
}

public sealed record ScopeIdentityQuery : IRequest<IServiceProvider?>;

public sealed class ScopeIdentityHandler : IRequestHandler<ScopeIdentityQuery, IServiceProvider?>
{
	public ValueTask<IServiceProvider?> HandleAsync(ScopeIdentityQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(RequestScopeAccessor.Current);
}

public sealed record EndlessStreamRequest : IStreamRequest<int>;

public sealed class EndlessStreamHandler : IStreamRequestHandler<EndlessStreamRequest, int>
{
	public async IAsyncEnumerable<int> HandleAsync(EndlessStreamRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; ; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			await Task.Yield();
			yield return i;
		}
	}
}

public sealed record ScopedPagedRequest : IStreamPagedRequest<bool>;

public sealed class ScopedPagedHandler : IStreamPagedRequestHandler<ScopedPagedRequest, bool>
{
	public IAsyncPagedEnumerable<bool> HandleAsync(ScopedPagedRequest request, CancellationToken cancellationToken = default) =>
		new ScopedStreamHandler().HandleAsync(new ScopedStreamRequest(), cancellationToken).ToAsyncPagedEnumerable(2);
}

public sealed record KindQuery<TMarker> : IRequest<string>;

public sealed class KindQueryHandler<TMarker> : IRequestHandler<KindQuery<TMarker>, string>
{
	public ValueTask<string> HandleAsync(KindQuery<TMarker> request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(typeof(TMarker).Name);
}

/// <summary>Calls the rest of the chain twice, as a retry does.</summary>
public sealed class RetryingVoid : IPipelineBehavior<ShapeCommand>
{
	public async ValueTask HandleAsync(ShapeCommand context, RequestHandler nextHandler, CancellationToken cancellationToken)
	{
		await nextHandler().ConfigureAwait(false);
		await nextHandler().ConfigureAwait(false);
	}
}
