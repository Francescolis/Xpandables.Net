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
using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers.Tests;

/// <summary>A3: one handler run per key under concurrent misses, a scope per caller, invalidation.</summary>
public sealed class CachingSingleFlightTests : IDisposable
{
	private readonly MemoryCache _memory = new(new MemoryCacheOptions());
	private readonly RequestCache _cache;

	public CachingSingleFlightTests() => _cache = new RequestCache(_memory);

	public void Dispose() => _memory.Dispose();

	[Fact]
	public async Task ConcurrentMisses_RunTheHandlerOnce()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;
		RequestHandler<string> handler = () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask<string>(gate.Task);
		};

		Task<string>[] calls =
		[
			.. Enumerable.Range(0, 10).Select(_ => behavior.HandleAsync(new ScopedQuery("k", null), handler).AsTask())
		];
		gate.SetResult("value");
		string[] results = await Task.WhenAll(calls);

		Assert.Equal(1, runs);
		Assert.All(results, result => Assert.Equal("value", result));
	}

	[Fact]
	public async Task Scope_SeparatesCallers()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		int runs = 0;
		RequestHandler<string> handler = () => new ValueTask<string>($"run {Interlocked.Increment(ref runs)}");

		string alice = await behavior.HandleAsync(new ScopedQuery("k", "alice"), handler);
		string bob = await behavior.HandleAsync(new ScopedQuery("k", "bob"), handler);
		string aliceAgain = await behavior.HandleAsync(new ScopedQuery("k", "alice"), handler);

		Assert.Equal("run 1", alice);
		Assert.Equal("run 2", bob);
		Assert.Equal("run 1", aliceAgain);
	}

	[Fact]
	public async Task ScopedAndUnscopedKeys_NeverCollide()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		int runs = 0;
		RequestHandler<string> handler = () => new ValueTask<string>($"run {Interlocked.Increment(ref runs)}");

		// "5:alice:x" unscoped and "x" in scope "alice" would share "{type}:5:alice:x" without the scope marker.
		await behavior.HandleAsync(new ScopedQuery("5:alice:x", null), handler);
		string scoped = await behavior.HandleAsync(new ScopedQuery("x", "alice"), handler);

		Assert.Equal("run 2", scoped);
	}

	[Fact]
	public async Task Remove_RunsTheHandlerAgain()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		int runs = 0;
		RequestHandler<string> handler = () => new ValueTask<string>($"run {Interlocked.Increment(ref runs)}");

		await behavior.HandleAsync(new ScopedQuery("k", "alice"), handler);
		_cache.Remove<ScopedQuery>("k", "alice");
		string after = await behavior.HandleAsync(new ScopedQuery("k", "alice"), handler);

		Assert.Equal("run 2", after);
	}

	[Fact]
	public async Task RemoveDuringARun_DoesNotCacheTheStaleResponse()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

		Task<string> stale = behavior
			.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>(gate.Task))
			.AsTask();
		_cache.Remove<ScopedQuery>("k");
		gate.SetResult("stale");
		Assert.Equal("stale", await stale);

		string fresh = await behavior.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>("fresh"));

		Assert.Equal("fresh", fresh);
	}

	[Fact]
	public async Task CancelledLeader_HandsTheRunToAWaiter()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		using var leaderCancellation = new CancellationTokenSource();
		var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

		Task<string> leader = behavior.HandleAsync(
			new ScopedQuery("k", null),
			() => new ValueTask<string>(never.Task.WaitAsync(leaderCancellation.Token)),
			leaderCancellation.Token).AsTask();
		Task<string> waiter = behavior
			.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>("waiter"))
			.AsTask();
		leaderCancellation.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leader);
		Assert.Equal("waiter", await waiter);
	}

	[Fact]
	public async Task Failure_IsSharedWithTheWaiters_AndNotCached()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

		Task<string> leader = behavior
			.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>(gate.Task))
			.AsTask();
		Task<string> waiter = behavior
			.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>("unused"))
			.AsTask();
		gate.SetException(new InvalidOperationException("down"));

		await Assert.ThrowsAsync<InvalidOperationException>(() => leader);
		await Assert.ThrowsAsync<InvalidOperationException>(() => waiter);
		Assert.Equal("up", await behavior.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>("up")));
	}

	[Fact]
	public async Task CancelledWaiter_LeavesTheRunToItsLeader()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var waiterCancellation = new CancellationTokenSource();
		int runs = 0;
		RequestHandler<string> handler = () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask<string>(gate.Task);
		};

		Task<string> leader = behavior.HandleAsync(new ScopedQuery("k", null), handler).AsTask();
		Task<string> waiter = behavior
			.HandleAsync(new ScopedQuery("k", null), handler, waiterCancellation.Token)
			.AsTask();
		waiterCancellation.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
		gate.SetResult("value");

		Assert.Equal("value", await leader);
		Assert.Equal("value", await behavior.HandleAsync(new ScopedQuery("k", null), handler));
		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task RemovedRun_LeavesTheKeyToTheRunThatStartedAfterTheRemoval()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var staleGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		var freshGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;
		RequestHandler<string> Gated(TaskCompletionSource<string> gate) => () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask<string>(gate.Task);
		};

		Task<string> stale = behavior.HandleAsync(new ScopedQuery("k", null), Gated(staleGate)).AsTask();
		_cache.Remove<ScopedQuery>("k");
		Task<string> fresh = behavior.HandleAsync(new ScopedQuery("k", null), Gated(freshGate)).AsTask();
		staleGate.SetResult("stale");
		Assert.Equal("stale", await stale);
		Task<string> joined = behavior.HandleAsync(new ScopedQuery("k", null), Gated(staleGate)).AsTask();
		freshGate.SetResult("fresh");

		Assert.Equal("fresh", await fresh);
		Assert.Equal("fresh", await joined);
		Assert.Equal("fresh", await behavior.HandleAsync(new ScopedQuery("k", null), Gated(staleGate)));
		Assert.Equal(2, runs);
	}

	[Fact]
	public async Task RemovedRun_CompletingAfterTheNewRun_KeepsTheNewEntry()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var staleGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;

		Task<string> stale = behavior
			.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>(staleGate.Task))
			.AsTask();
		_cache.Remove<ScopedQuery>("k");
		string fresh = await behavior.HandleAsync(new ScopedQuery("k", null), () => new ValueTask<string>("fresh"));
		staleGate.SetResult("stale");
		Assert.Equal("stale", await stale);

		string later = await behavior.HandleAsync(
			new ScopedQuery("k", null),
			() => new ValueTask<string>($"run {Interlocked.Increment(ref runs)}"));

		Assert.Equal("fresh", fresh);
		Assert.Equal("fresh", later);
		Assert.Equal(0, runs);
	}

	[Fact]
	public async Task HandlerCancellation_IsSharedWithTheWaiters_LikeAnyFailure()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;

		Task<string> leader = behavior
			.HandleAsync(new ScopedQuery("k", null), () =>
			{
				Interlocked.Increment(ref runs);
				return new ValueTask<string>(gate.Task);
			})
			.AsTask();
		Task<string> waiter = behavior
			.HandleAsync(new ScopedQuery("k", null), () =>
			{
				Interlocked.Increment(ref runs);
				return new ValueTask<string>("waiter");
			})
			.AsTask();
		gate.SetException(new TaskCanceledException("timeout"));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leader);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task CancelledLeader_HandsTheRunToOneWaiter()
	{
		var behavior = new CachingBehavior<ScopedQuery, string>(_cache);
		using var leaderCancellation = new CancellationTokenSource();
		var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;
		RequestHandler<string> handler = () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask<string>(gate.Task);
		};

		Task<string> leader = behavior.HandleAsync(
			new ScopedQuery("k", null),
			() =>
			{
				Interlocked.Increment(ref runs);
				return new ValueTask<string>(never.Task.WaitAsync(leaderCancellation.Token));
			},
			leaderCancellation.Token).AsTask();
		Task<string>[] waiters =
		[
			.. Enumerable.Range(0, 5).Select(_ => behavior.HandleAsync(new ScopedQuery("k", null), handler).AsTask())
		];
		leaderCancellation.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leader);
		gate.SetResult("again");

		Assert.All(await Task.WhenAll(waiters), result => Assert.Equal("again", result));
		Assert.Equal(2, runs);
	}

	[Fact]
	public async Task ConcurrentVoidMisses_RunTheHandlerOnce()
	{
		var behavior = new CachingBehavior<CachedCommand>(_cache);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;
		RequestHandler handler = () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask(gate.Task);
		};

		Task[] calls =
		[
			.. Enumerable.Range(0, 10).Select(_ => behavior.HandleAsync(new CachedCommand(), handler).AsTask())
		];
		gate.SetResult();
		await Task.WhenAll(calls);

		Assert.Equal(1, runs);
	}

	[Fact]
	public async Task UncachedResponse_ReachesTheWaiters_AndIsNotCached()
	{
		var behavior = new CachingBehavior<NeverCachedQuery, string>(_cache);
		var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		int runs = 0;
		RequestHandler<string> handler = () =>
		{
			Interlocked.Increment(ref runs);
			return new ValueTask<string>(gate.Task);
		};

		Task<string> leader = behavior.HandleAsync(new NeverCachedQuery(), handler).AsTask();
		Task<string> waiter = behavior.HandleAsync(new NeverCachedQuery(), handler).AsTask();
		gate.SetResult("value");

		Assert.Equal("value", await leader);
		Assert.Equal("value", await waiter);
		Assert.Equal(1, runs);
		Assert.Equal("value", await behavior.HandleAsync(new NeverCachedQuery(), handler));
		Assert.Equal(2, runs);
	}
}

public sealed record ScopedQuery(string CacheKey, string? CacheScope) : IRequest<string>, ICacheableRequest;
