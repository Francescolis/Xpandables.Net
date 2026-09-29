using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

public sealed class PipelineCoreTests
{
	[Fact]
	public async Task Dispatch_DoesNotReorderTheContainersBehaviorArray()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXHandlerOptions(new HandlerOptions
		{
			BehaviorOrders =
			[
				new() { PipelineName = nameof(CoreBehaviorB), Order = 0 },
				new() { PipelineName = nameof(CoreBehaviorA), Order = 1 }
			],
			PreBehaviorOrders = [],
			PostBehaviorOrders = []
		});
		services.AddXRequestHandler<CoreQuery, string, CoreQueryHandler>();
		services.AddXPipelineBehavior<CoreQuery, string, CoreBehaviorA>();
		services.AddXPipelineBehavior<CoreQuery, string, CoreBehaviorB>();
		await using ServiceProvider root = services.BuildServiceProvider();
		await using AsyncServiceScope scope = root.CreateAsyncScope();

		Type[] before = [.. scope.ServiceProvider.GetServices<IPipelineBehavior<CoreQuery, string>>().Select(b => b.GetType())];
		string result = await scope.ServiceProvider.GetRequiredService<IMediator>().SendAsync<CoreQuery, string>(new CoreQuery());
		Type[] after = [.. scope.ServiceProvider.GetServices<IPipelineBehavior<CoreQuery, string>>().Select(b => b.GetType())];

		Assert.Equal("handler|A|B", result);
		Assert.Equal([typeof(CoreBehaviorA), typeof(CoreBehaviorB)], before);
		Assert.Equal(before, after);
	}

	[Fact]
	public async Task StreamDispatch_RunsPreBehaviors()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		List<int> items = await provider.GetRequiredService<IMediator>()
			.CreateStreamAsync<CoreStreamRequest, int>(new CoreStreamRequest()).ToListAsync();

		Assert.Equal([1, 2], items);
		Assert.Equal(["PRE", "ITEM 1", "ITEM 2"], log.Entries);
	}

	[Fact]
	public async Task PagedDispatch_RunsPreBehaviors()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CorePagedRequest, int>(new CorePagedRequest());
		Assert.Empty(log.Entries);

		Pagination pagination = await paged.GetPaginationAsync();
		List<int> items = await paged.ToListAsync();

		Assert.Equal(2, pagination.TotalCount);
		Assert.Equal([1, 2], items);
		Assert.Equal(["PRE", "ITEM 1", "ITEM 2"], log.Entries);
	}

	[Fact]
	public async Task CreateStreamAsync_MissingHandler_ThrowsAtTheCall()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		await using ServiceProvider provider = services.BuildServiceProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		Assert.Throws<InvalidOperationException>(() => mediator.CreateStreamAsync<CoreStreamRequest, int>(new CoreStreamRequest()));
		Assert.Throws<InvalidOperationException>(() => mediator.CreateStreamAsync((IStreamRequest<int>)new CoreStreamRequest()));
	}

	[Fact]
	public async Task Dispatch_ResolvesEachBehaviorOnce()
	{
		var log = new CoreLog();
		var services = new ServiceCollection();
		services.AddSingleton(log);
		services.AddXRequestHandler<CoreQuery, string, CoreQueryHandler>();
		services.AddTransient<IPipelineBehavior<CoreQuery, string>, CoreCountingBehavior>();
		await using ServiceProvider root = services.BuildServiceProvider();

		string result = await InternalPipeline.SendAsync<CoreQuery, string>(new NonArrayServiceProvider(root), new CoreQuery());

		Assert.Equal("handler|counted", result);
		Assert.Equal(["CONSTRUCTED"], log.Entries);
	}

	[Fact]
	public async Task PagedDispatch_WithPreBehaviors_DisposesTheSourceOnce()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CorePagedRequest, int>(new CorePagedRequest());
		_ = await paged.ToListAsync();
		await paged.DisposeAsync();
		await paged.WithStrategy(PaginationStrategy.PageAware).DisposeAsync();

		Assert.Equal(1, log.Entries.Count(entry => entry == "DISPOSED"));
	}

	[Fact]
	public async Task PagedDispatch_WithPreBehaviors_AppliesTheViewStrategyToTheSource()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CorePagedRequest, int>(new CorePagedRequest())
			.WithStrategy(PaginationStrategy.PageAware);
		await using IAsyncPagedEnumerator<int> enumerator = paged.GetAsyncEnumerator();

		Assert.True(await enumerator.MoveNextAsync());
		Assert.Equal(PaginationStrategy.PageAware, enumerator.Strategy);
	}

	[Fact]
	public async Task PagedDispatch_WithAFailingPreBehavior_RunsItAgainOnTheNextUse()
	{
		var log = new CoreLog();
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddXStreamPagedRequestHandler<CoreFailingPagedRequest, int, CoreFailingPagedHandler>();
		services.AddXPipelinePreBehavior<CoreFailingPagedRequest, CoreFailingPagedPreBehavior>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CoreFailingPagedRequest, int>(new CoreFailingPagedRequest());

		await Assert.ThrowsAsync<InvalidOperationException>(() => paged.GetPaginationAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(async () => await paged.ToListAsync());

		Assert.Equal(["PRE", "PRE"], log.Entries);
	}

	[Fact]
	public async Task PagedDispatch_CancellingTheEnumeration_CancelsARunningPreBehavior()
	{
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(started);
		services.AddXStreamPagedRequestHandler<CoreBlockedPagedRequest, int, CoreBlockedPagedHandler>();
		services.AddXPipelinePreBehavior<CoreBlockedPagedRequest, CoreBlockingPreBehavior>();
		await using ServiceProvider provider = services.BuildServiceProvider();
		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CoreBlockedPagedRequest, int>(new CoreBlockedPagedRequest());
		using var cancellation = new CancellationTokenSource();

		Task enumeration = Task.Run(async () =>
		{
			await foreach (int _ in paged.WithCancellation(cancellation.Token))
			{
			}
		});
		await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		await cancellation.CancelAsync();

		// The pre-behavior honours its token: cancelling the enumeration reaches it, rather than waiting for it.
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumeration.WaitAsync(TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public async Task PagedDispatch_WithPreBehaviors_TwoViews_RunThePreBehaviorsOnce()
	{
		var log = new CoreLog();
		await using ServiceProvider provider = BuildStreamProvider(log);

		IAsyncPagedEnumerable<int> paged = provider.GetRequiredService<IMediator>()
			.CreateStreamPagedAsync<CorePagedRequest, int>(new CorePagedRequest());
		_ = await paged.GetPaginationAsync();
		_ = await paged.WithStrategy(PaginationStrategy.PageAware).ToListAsync();

		Assert.Equal(1, log.Entries.Count(entry => entry == "PRE"));
	}

	[Theory]
	[InlineData("System.Handlers.RequestPipelineCache`1")]
	[InlineData("System.Handlers.RequestPipelineCache`2")]
	[InlineData("System.Handlers.StreamPipelineCache`2")]
	[InlineData("System.Handlers.StreamPagedPipelineCache`2")]
	public void PipelineCaches_AreNotPublic(string typeName) =>
		Assert.False(typeof(IMediator).Assembly.GetType(typeName, throwOnError: true)!.IsPublic);

	private static ServiceProvider BuildStreamProvider(CoreLog log)
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddSingleton(log);
		services.AddXStreamRequestHandler<CoreStreamRequest, int, CoreStreamHandler>();
		services.AddXPipelinePreBehavior<CoreStreamRequest, CoreStreamPreBehavior>();
		services.AddXStreamPagedRequestHandler<CorePagedRequest, int, CorePagedHandler>();
		services.AddXPipelinePreBehavior<CorePagedRequest, CorePagedPreBehavior>();
		return services.BuildServiceProvider();
	}
}

/// <summary>Calls the internal request pipeline directly, so a test can hand it a custom provider.</summary>
internal static class InternalPipeline
{
	public static ValueTask<TResponse> SendAsync<TRequest, TResponse>(IServiceProvider provider, TRequest request)
		where TRequest : class, IRequest<TResponse>
	{
		Type cache = typeof(IMediator).Assembly.GetType("System.Handlers.RequestPipelineCache`2", throwOnError: true)!
			.MakeGenericType(typeof(TRequest), typeof(TResponse));
		var handler = (Func<IServiceProvider, TRequest, CancellationToken, ValueTask<TResponse>>)cache
			.GetField("HandlerAsync", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
		return handler(provider, request, CancellationToken.None);
	}
}

/// <summary>A provider that returns enumerable services as a <see cref="List{T}"/> built at resolution, as some containers do.</summary>
internal sealed class NonArrayServiceProvider(IServiceProvider inner) : IServiceProvider
{
	public object? GetService(Type serviceType)
	{
		if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
		{
			IList list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(serviceType.GenericTypeArguments[0]))!;
			foreach (object? service in (IEnumerable)inner.GetService(serviceType)!)
			{
				list.Add(service);
			}

			return list;
		}

		return inner.GetService(serviceType);
	}
}

public sealed class CoreLog
{
	public List<string> Entries { get; } = [];
}

public sealed record CoreQuery : IRequest<string>;

public sealed class CoreQueryHandler : IRequestHandler<CoreQuery, string>
{
	public ValueTask<string> HandleAsync(CoreQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("handler");
}

public sealed class CoreBehaviorA : IPipelineBehavior<CoreQuery, string>
{
	public async ValueTask<string> HandleAsync(CoreQuery request, RequestHandler<string> next, CancellationToken cancellationToken = default) =>
		await next() + "|A";
}

public sealed class CoreBehaviorB : IPipelineBehavior<CoreQuery, string>
{
	public async ValueTask<string> HandleAsync(CoreQuery request, RequestHandler<string> next, CancellationToken cancellationToken = default) =>
		await next() + "|B";
}

public sealed class CoreCountingBehavior : IPipelineBehavior<CoreQuery, string>
{
	public CoreCountingBehavior(CoreLog log) => log.Entries.Add("CONSTRUCTED");

	public async ValueTask<string> HandleAsync(CoreQuery request, RequestHandler<string> next, CancellationToken cancellationToken = default) =>
		await next() + "|counted";
}

public sealed record CoreStreamRequest : IStreamRequest<int>;

public sealed class CoreStreamHandler(CoreLog log) : IStreamRequestHandler<CoreStreamRequest, int>
{
	public async IAsyncEnumerable<int> HandleAsync(CoreStreamRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 1; i <= 2; i++)
		{
			await Task.Yield();
			log.Entries.Add($"ITEM {i}");
			yield return i;
		}
	}
}

public sealed class CoreStreamPreBehavior(CoreLog log) : IPipelinePreBehavior<CoreStreamRequest>
{
	public ValueTask HandleAsync(CoreStreamRequest request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("PRE");
		return ValueTask.CompletedTask;
	}
}

public sealed record CorePagedRequest : IStreamPagedRequest<int>;

public sealed class CorePagedHandler(CoreLog log) : IStreamPagedRequestHandler<CorePagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(CorePagedRequest request, CancellationToken cancellationToken = default) =>
		new TrackingPagedEnumerable<int>(AsyncPagedEnumerable.Create(Items(), _ => ValueTask.FromResult(Pagination.FromTotalCount(2))), log);

	private async IAsyncEnumerable<int> Items()
	{
		for (int i = 1; i <= 2; i++)
		{
			await Task.Yield();
			log.Entries.Add($"ITEM {i}");
			yield return i;
		}
	}
}

public sealed class CorePagedPreBehavior(CoreLog log) : IPipelinePreBehavior<CorePagedRequest>
{
	public ValueTask HandleAsync(CorePagedRequest request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("PRE");
		return ValueTask.CompletedTask;
	}
}

public sealed record CoreFailingPagedRequest : IStreamPagedRequest<int>;

public sealed class CoreFailingPagedHandler : IStreamPagedRequestHandler<CoreFailingPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(CoreFailingPagedRequest request, CancellationToken cancellationToken = default) =>
		throw new NotSupportedException("The pre-behavior fails first.");
}

public sealed class CoreFailingPagedPreBehavior(CoreLog log) : IPipelinePreBehavior<CoreFailingPagedRequest>
{
	public ValueTask HandleAsync(CoreFailingPagedRequest request, CancellationToken cancellationToken = default)
	{
		log.Entries.Add("PRE");
		throw new InvalidOperationException("Denied.");
	}
}

public sealed record CoreBlockedPagedRequest : IStreamPagedRequest<int>;

public sealed class CoreBlockedPagedHandler : IStreamPagedRequestHandler<CoreBlockedPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(CoreBlockedPagedRequest request, CancellationToken cancellationToken = default) =>
		throw new NotSupportedException("The pre-behavior never completes.");
}

/// <summary>Signals that it started, then waits until its token is cancelled.</summary>
public sealed class CoreBlockingPreBehavior(TaskCompletionSource started) : IPipelinePreBehavior<CoreBlockedPagedRequest>
{
	public async ValueTask HandleAsync(CoreBlockedPagedRequest request, CancellationToken cancellationToken = default)
	{
		started.TrySetResult();
		await Task.Delay(Timeout.Infinite, cancellationToken);
	}
}

/// <summary>Forwards to a paged source and logs "DISPOSED" each time it is disposed.</summary>
public sealed class TrackingPagedEnumerable<T>(IAsyncPagedEnumerable<T> inner, CoreLog log) : IAsyncPagedEnumerable<T>
{
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => inner.GetAsyncEnumerator(cancellationToken);

	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) => inner.GetPaginationAsync(cancellationToken);

	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) => new TrackingPagedEnumerable<T>(inner.WithStrategy(strategy), log);

	public ValueTask DisposeAsync()
	{
		log.Entries.Add("DISPOSED");
		return inner.DisposeAsync();
	}
}
