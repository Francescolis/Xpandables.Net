using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>
/// The exception behaviors of stream and paged requests: the consumer's cancellation reaches the
/// handler, a failure keeps its stack trace, the inner paged sequence is released, and a cancellation
/// is never handed to an exception handler as if it were a failure.
/// </summary>
public sealed class StreamExceptionBehaviorCorrectnessTests
{
	private const int MaxItemsBeforeGivingUp = 50;

	[Fact]
	public async Task Stream_ConsumerCancellation_ReachesTheHandler()
	{
		using ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();
		using CancellationTokenSource consumer = new();

		int received = 0;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (int _ in mediator
				.CreateStreamAsync<EndlessStreamRequest, int>(new EndlessStreamRequest())
				.WithCancellation(consumer.Token))
			{
				consumer.Cancel();
				Assert.True(++received < MaxItemsBeforeGivingUp, "The handler never observed the consumer's token.");
			}
		});
	}

	[Fact]
	public async Task Paged_ConsumerCancellation_ReachesTheHandler()
	{
		using ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();
		using CancellationTokenSource consumer = new();

		int received = 0;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			IAsyncPagedEnumerator<int> enumerator = mediator
				.CreateStreamPagedAsync<EndlessPagedRequest, int>(new EndlessPagedRequest())
				.GetAsyncEnumerator(consumer.Token);
			await using (enumerator)
			{
				while (await enumerator.MoveNextAsync())
				{
					consumer.Cancel();
					Assert.True(++received < MaxItemsBeforeGivingUp, "The handler never observed the consumer's token.");
				}
			}
		});
	}

	[Fact]
	public async Task Stream_FailureWithoutExceptionHandler_KeepsTheHandlersStackTrace()
	{
		using ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (int _ in mediator.CreateStreamAsync<FailingStreamRequest, int>(new FailingStreamRequest()))
			{
			}
		});

		Assert.Contains(nameof(FailingStreamHandler.FailAfterOneItem), exception.StackTrace, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Paged_FailureWithoutExceptionHandler_KeepsTheHandlersStackTrace()
	{
		using ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (int _ in mediator.CreateStreamPagedAsync<FailingPagedRequest, int>(new FailingPagedRequest()))
			{
			}
		});

		Assert.Contains(nameof(FailingPagedHandler.FailAfterOneItem), exception.StackTrace, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Paged_DisposingTheResult_DisposesTheHandlersSequence()
	{
		using ServiceProvider provider = BuildProvider();
		IMediator mediator = provider.GetRequiredService<IMediator>();
		TrackedPagedHandler.Reset();

		IAsyncPagedEnumerable<int> paged = mediator.CreateStreamPagedAsync<TrackedPagedRequest, int>(new TrackedPagedRequest());
		await foreach (int _ in paged)
		{
		}

		await paged.DisposeAsync();

		Assert.True(TrackedPagedHandler.Disposed, "The sequence returned by the handler was never disposed.");
	}

	[Fact]
	public async Task Stream_ConsumerCancellation_IsNotHandedToTheExceptionHandler()
	{
		using ServiceProvider provider = BuildProvider(withExceptionHandlers: true);
		IMediator mediator = provider.GetRequiredService<IMediator>();
		using CancellationTokenSource consumer = new();
		RecordingExceptionHandler.Reset();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			int received = 0;
			await foreach (int _ in mediator
				.CreateStreamAsync<EndlessStreamRequest, int>(new EndlessStreamRequest())
				.WithCancellation(consumer.Token))
			{
				consumer.Cancel();
				Assert.True(++received < MaxItemsBeforeGivingUp, "The handler never observed the consumer's token.");
			}
		});

		Assert.Equal(0, RecordingExceptionHandler.Calls);
	}

	[Fact]
	public async Task Paged_DispatchCancellation_IsNotHandedToTheExceptionHandler()
	{
		using ServiceProvider provider = BuildProvider(withExceptionHandlers: true);
		IMediator mediator = provider.GetRequiredService<IMediator>();
		using CancellationTokenSource dispatch = new();
		RecordingExceptionHandler.Reset();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			int received = 0;
			await foreach (int _ in mediator.CreateStreamPagedAsync<EndlessPagedRequest, int>(
				new EndlessPagedRequest(), dispatch.Token))
			{
				dispatch.Cancel();
				Assert.True(++received < MaxItemsBeforeGivingUp, "The handler never observed the dispatch token.");
			}
		});

		Assert.Equal(0, RecordingExceptionHandler.Calls);
	}

	[Fact]
	public async Task Stream_Failure_IsStillHandedToTheExceptionHandler()
	{
		using ServiceProvider provider = BuildProvider(withExceptionHandlers: true);
		IMediator mediator = provider.GetRequiredService<IMediator>();
		RecordingExceptionHandler.Reset();

		List<int> items = [];
		await foreach (int item in mediator.CreateStreamAsync<FailingStreamRequest, int>(new FailingStreamRequest()))
		{
			items.Add(item);
		}

		Assert.Equal([1, RecordingExceptionHandler.RecoveredValue], items);
		Assert.Equal(1, RecordingExceptionHandler.Calls);
	}

	private static ServiceProvider BuildProvider(bool withExceptionHandlers = false)
	{
		ServiceCollection services = new();
		services.AddXMediator();
		services.AddXExceptionBehavior();
		services.AddXStreamRequestHandler<EndlessStreamRequest, int, EndlessStreamHandler>();
		services.AddXStreamRequestHandler<FailingStreamRequest, int, FailingStreamHandler>();
		services.AddXStreamPagedRequestHandler<EndlessPagedRequest, int, EndlessPagedHandler>();
		services.AddXStreamPagedRequestHandler<FailingPagedRequest, int, FailingPagedHandler>();
		services.AddXStreamPagedRequestHandler<TrackedPagedRequest, int, TrackedPagedHandler>();

		if (withExceptionHandlers)
		{
			services.AddScoped<IRequestHandlerException<EndlessStreamRequest, int>, RecordingExceptionHandler>();
			services.AddScoped<IRequestHandlerException<FailingStreamRequest, int>, RecordingExceptionHandler>();
			services.AddScoped<IRequestHandlerException<EndlessPagedRequest, int>, RecordingExceptionHandler>();
		}

		return services.BuildServiceProvider();
	}
}

public sealed record EndlessStreamRequest : IStreamRequest<int>;

public sealed record FailingStreamRequest : IStreamRequest<int>;

public sealed record EndlessPagedRequest : IStreamPagedRequest<int>;

public sealed record FailingPagedRequest : IStreamPagedRequest<int>;

public sealed record TrackedPagedRequest : IStreamPagedRequest<int>;

internal static class EndlessItems
{
	public static async IAsyncEnumerable<int> Produce([EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; ; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			await Task.Yield();
			yield return i;
		}
	}
}

public sealed class EndlessStreamHandler : IStreamRequestHandler<EndlessStreamRequest, int>
{
	public IAsyncEnumerable<int> HandleAsync(EndlessStreamRequest request, CancellationToken cancellationToken = default) =>
		EndlessItems.Produce(cancellationToken);
}

public sealed class EndlessPagedHandler : IStreamPagedRequestHandler<EndlessPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(EndlessPagedRequest request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(
			EndlessItems.Produce(cancellationToken),
			_ => ValueTask.FromResult(Pagination.Empty));
}

public sealed class FailingStreamHandler : IStreamRequestHandler<FailingStreamRequest, int>
{
	public IAsyncEnumerable<int> HandleAsync(FailingStreamRequest request, CancellationToken cancellationToken = default) =>
		FailAfterOneItem();

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static async IAsyncEnumerable<int> FailAfterOneItem()
	{
		await Task.Yield();
		yield return 1;
		throw new InvalidOperationException("The handler failed.");
	}
}

public sealed class FailingPagedHandler : IStreamPagedRequestHandler<FailingPagedRequest, int>
{
	public IAsyncPagedEnumerable<int> HandleAsync(FailingPagedRequest request, CancellationToken cancellationToken = default) =>
		AsyncPagedEnumerable.Create(FailAfterOneItem(), _ => ValueTask.FromResult(Pagination.Empty));

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static async IAsyncEnumerable<int> FailAfterOneItem()
	{
		await Task.Yield();
		yield return 1;
		throw new InvalidOperationException("The handler failed.");
	}
}

public sealed class TrackedPagedHandler : IStreamPagedRequestHandler<TrackedPagedRequest, int>
{
	private static int s_disposed;

	public static bool Disposed => Volatile.Read(ref s_disposed) != 0;

	public static void Reset() => Volatile.Write(ref s_disposed, 0);

	public IAsyncPagedEnumerable<int> HandleAsync(TrackedPagedRequest request, CancellationToken cancellationToken = default) =>
		new Tracked(AsyncPagedEnumerable.Create(
			new[] { 1, 2 }.ToAsyncEnumerable(),
			_ => ValueTask.FromResult(Pagination.FromTotalCount(2))));

	private sealed class Tracked(IAsyncPagedEnumerable<int> inner) : IAsyncPagedEnumerable<int>
	{
		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) =>
			new Tracked(inner.WithStrategy(strategy));

		public async ValueTask DisposeAsync()
		{
			Volatile.Write(ref s_disposed, 1);
			await inner.DisposeAsync();
		}
	}
}

public sealed class RecordingExceptionHandler :
	IRequestHandlerException<EndlessStreamRequest, int>,
	IRequestHandlerException<FailingStreamRequest, int>,
	IRequestHandlerException<EndlessPagedRequest, int>
{
	public const int RecoveredValue = -1;

	private static int s_calls;

	public static int Calls => Volatile.Read(ref s_calls);

	public static void Reset() => Volatile.Write(ref s_calls, 0);

	public ValueTask<int> HandleAsync(EndlessStreamRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		Record();

	public ValueTask<int> HandleAsync(FailingStreamRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		Record();

	public ValueTask<int> HandleAsync(EndlessPagedRequest request, Exception exception, CancellationToken cancellationToken = default) =>
		Record();

	private static ValueTask<int> Record()
	{
		Interlocked.Increment(ref s_calls);
		return ValueTask.FromResult(RecoveredValue);
	}
}
