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

namespace System.Net.Tests;

public sealed class MemoryAwareCacheTests
{
	private sealed class Counter
	{
		public int Value;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference SeedAndDrop(MemoryAwareCache<string, object> cache, Counter counter)
	{
		object first = cache.GetOrAdd("key", _ =>
		{
			counter.Value++;
			return new object();
		});

		// Returned as a weak reference only, so nothing roots the value once this frame is gone.
		return new WeakReference(first);
	}

	[Fact]
	public void GetOrAdd_AfterValueCollected_ReplacesDeadEntryInsteadOfReinvokingFactoryForever()
	{
		using var cache = new MemoryAwareCache<string, object>();
		var counter = new Counter();

		WeakReference weak = SeedAndDrop(cache, counter);

		Assert.Equal(1, counter.Value);

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(weak.IsAlive);

		// The value is gone, so this call legitimately rebuilds it.
		object second = cache.GetOrAdd("key", _ =>
		{
			counter.Value++;
			return new object();
		});

		Assert.Equal(2, counter.Value);

		// Regression: the collected entry used to keep occupying the key, so TryAdd silently failed
		// and every later call re-ran the factory while TryGetValue kept missing.
		object third = cache.GetOrAdd("key", _ =>
		{
			counter.Value++;
			return new object();
		});

		Assert.Equal(2, counter.Value);
		Assert.Same(second, third);

		Assert.True(cache.TryGetValue("key", out object? fetched));
		Assert.Same(second, fetched);

		GC.KeepAlive(second);
	}

	[Fact]
	public void GetOrAdd_ExistingLiveValue_DoesNotInvokeFactory()
	{
		using var cache = new MemoryAwareCache<string, object>();
		var counter = new Counter();

		object first = cache.GetOrAdd("key", _ => { counter.Value++; return new object(); });
		object second = cache.GetOrAdd("key", _ => { counter.Value++; return new object(); });

		Assert.Equal(1, counter.Value);
		Assert.Same(first, second);
	}

	[Fact]
	public void Clear_AfterDispose_IsNoOp()
	{
		var cache = new MemoryAwareCache<string, object>();
		cache.Dispose();

		// Regression: Clear threw ObjectDisposedException while TryGetValue returned false,
		// giving the same type two different disposed-state contracts.
		cache.Clear();

		Assert.False(cache.TryGetValue("anything", out _));
	}

	[Fact]
	public void Dispose_IsIdempotent()
	{
		var cache = new MemoryAwareCache<string, object>();

		cache.Dispose();
		cache.Dispose();
	}

	[Fact]
	public void ZeroCleanupInterval_NeverEvictsEntries()
	{
		// A zero interval disables the sweep; a zero maxAge sets no age limit on reads.
		using var cache = new MemoryAwareCache<string, object>(TimeSpan.Zero, TimeSpan.Zero);

		object value = new();
		_ = cache.AddOrUpdate("key", value);

		Assert.True(cache.TryGetValue("key", out object? fetched));
		Assert.Same(value, fetched);

		GC.KeepAlive(value);
	}

	[Fact]
	public async Task PositiveCleanupInterval_EvictsExpiredEntriesRepeatedly()
	{
		using var cache = new MemoryAwareCache<string, object>(
			TimeSpan.FromMilliseconds(25),
			TimeSpan.FromMilliseconds(1));

		object first = new();
		_ = cache.AddOrUpdate("a", first);

		await WaitUntilAbsentAsync(cache, "a");

		// A second round proves the timer is periodic rather than one-shot.
		object second = new();
		_ = cache.AddOrUpdate("b", second);

		await WaitUntilAbsentAsync(cache, "b");

		GC.KeepAlive(first);
		GC.KeepAlive(second);
	}

	[Fact]
	public void Constructor_NullTimeProvider_Throws() =>
		Assert.Throws<ArgumentNullException>(() => new MemoryAwareCache<string, object>(TimeSpan.FromMinutes(1), TimeSpan.Zero, null!));

	[Fact]
	public void ZeroCleanupInterval_WithTimeProvider_CreatesNoTimer()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(TimeSpan.Zero, TimeSpan.FromMinutes(1), time);

		Assert.Empty(time.Timers);
	}

	[Fact]
	public void Cleanup_UsesTimeProviderForEntryAge()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), time);
		ManualTimer timer = Assert.Single(time.Timers);
		Assert.Equal(TimeSpan.FromMinutes(1), timer.Period);

		object value = new();
		_ = cache.AddOrUpdate("key", value);

		time.Advance(TimeSpan.FromMinutes(5));
		timer.Fire();
		Assert.True(cache.TryGetValue("key", out object? fetched));
		Assert.Same(value, fetched);

		time.Advance(TimeSpan.FromTicks(1));
		timer.Fire();
		Assert.False(cache.TryGetValue("key", out _));

		GC.KeepAlive(value);
	}

	[Fact]
	public void Dispose_CalledConcurrently_DisposesTimerOnce()
	{
		int participants = Math.Clamp(Environment.ProcessorCount, 2, 8);

		for (int iteration = 0; iteration < 50; iteration++)
		{
			var time = new ManualTimeProvider();
			var cache = new MemoryAwareCache<string, object>(TimeSpan.FromMinutes(1), TimeSpan.Zero, time);
			ManualTimer timer = Assert.Single(time.Timers);

			// Dedicated threads: the barrier blocks them, which must not starve the thread pool.
			using var barrier = new Barrier(participants);
			Thread[] threads = [.. Enumerable.Range(0, participants).Select(_ => new Thread(() =>
			{
				barrier.SignalAndWait();
				cache.Dispose();
			}))];
			Array.ForEach(threads, thread => thread.Start());
			Array.ForEach(threads, thread => thread.Join());

			Assert.Equal(1, timer.DisposeCount);
			_ = Assert.Throws<ObjectDisposedException>(() => cache.AddOrUpdate("key", new object()));
		}
	}

	[Fact]
	public void Cleanup_EntryReplacedDuringSweep_KeepsReplacement()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<HookedKey, object>(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), time);
		ManualTimer timer = Assert.Single(time.Timers);

		var key = new HookedKey();
		object stale = new();
		_ = cache.AddOrUpdate(key, stale);
		time.Advance(TimeSpan.FromMinutes(6));

		// The sweep hashes the key only when it removes it: after it selected the expired entry, before removal.
		// Writing a fresh entry at that point reproduces a concurrent AddOrUpdate racing the sweep.
		object fresh = new();
		key.OnNextHash = () => cache.AddOrUpdate(key, fresh);
		timer.Fire();

		Assert.True(cache.TryGetValue(key, out object? fetched));
		Assert.Same(fresh, fetched);

		GC.KeepAlive(stale);
	}

	[Fact] // defect: the parameterless cache never swept
	public void DefaultCache_SweepsEveryFiveMinutes()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(time);

		ManualTimer timer = Assert.Single(time.Timers);
		Assert.Equal(TimeSpan.FromMinutes(5), timer.Period);
	}

	[Fact] // defect: a read returned an expired entry until the next sweep
	public void Read_ExpiredEntry_IsAMiss()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(TimeSpan.Zero, TimeSpan.FromMinutes(1), time);
		object stale = new();
		_ = cache.AddOrUpdate("key", stale);

		time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromTicks(1));

		Assert.False(cache.TryGetValue("key", out _));
		Assert.NotSame(stale, cache.GetOrAdd("key", static _ => new object()));
		GC.KeepAlive(stale);
	}

	[Fact] // defect: concurrent misses each ran the factory
	public void GetOrAdd_ConcurrentMisses_RunTheFactoryOnce()
	{
		using var cache = new MemoryAwareCache<string, object>();
		int runs = 0;
		int participants = Math.Clamp(Environment.ProcessorCount, 2, 8);
		object[] seen = new object[participants];
		using var barrier = new Barrier(participants);

		Thread[] threads = [.. Enumerable.Range(0, participants).Select(index => new Thread(() =>
		{
			barrier.SignalAndWait();
			seen[index] = cache.GetOrAdd("key", key =>
			{
				_ = Interlocked.Increment(ref runs);
				Thread.Sleep(50);
				return new object();
			});
		}))];
		Array.ForEach(threads, static thread => thread.Start());
		Array.ForEach(threads, static thread => thread.Join());

		Assert.Equal(1, runs);
		Assert.All(seen, value => Assert.Same(seen[0], value));
	}

	[Fact] // defect: a throwing factory left no trace, the next call ran it again but not under the key's gate
	public void GetOrAdd_FactoryThrows_PropagatesAndTheNextCallRunsTheFactoryAgain()
	{
		using var cache = new MemoryAwareCache<string, object>();

		Assert.Throws<InvalidOperationException>(() => cache.GetOrAdd("key", static _ => throw new InvalidOperationException()));

		object built = cache.GetOrAdd("key", static _ => new object());
		Assert.Same(built, cache.GetOrAdd("key", static _ => throw new InvalidOperationException("must not run")));
	}

	[Fact] // defect: the gate was dropped when the factory threw, so a waiter and a newcomer built the key at once
	public void GetOrAdd_AfterAFactoryThrew_BuildsStaySerialized()
	{
		using var cache = new MemoryAwareCache<string, object>();
		using var firstStarted = new ManualResetEventSlim();
		using var firstRelease = new ManualResetEventSlim();
		using var waiterStarted = new ManualResetEventSlim();
		using var waiterRelease = new ManualResetEventSlim();
		int concurrent = 0;
		int maxConcurrent = 0;

		void Enter()
		{
			int now = Interlocked.Increment(ref concurrent);
			int seen;
			while (now > (seen = Volatile.Read(ref maxConcurrent)) && Interlocked.CompareExchange(ref maxConcurrent, now, seen) != seen)
			{
			}
		}

		var first = new Thread(() => Assert.Throws<InvalidOperationException>(() => cache.GetOrAdd("key", key =>
		{
			Enter();
			firstStarted.Set();
			firstRelease.Wait();
			_ = Interlocked.Decrement(ref concurrent);
			throw new InvalidOperationException();
		})));
		first.Start();
		firstStarted.Wait();

		object? waiterValue = null;
		var waiter = new Thread(() => waiterValue = cache.GetOrAdd("key", key =>
		{
			Enter();
			waiterStarted.Set();
			waiterRelease.Wait();
			_ = Interlocked.Decrement(ref concurrent);
			return new object();
		}));
		waiter.Start();
		Thread.Sleep(100); // lets the waiter reach the gate; the outcome does not depend on it
		firstRelease.Set();
		waiterStarted.Wait();

		object? newcomerValue = null;
		var newcomer = new Thread(() => newcomerValue = cache.GetOrAdd("key", key =>
		{
			Enter();
			_ = Interlocked.Decrement(ref concurrent);
			return new object();
		}));
		newcomer.Start();
		Thread.Sleep(100);
		waiterRelease.Set();
		first.Join();
		waiter.Join();
		newcomer.Join();

		Assert.Equal(1, maxConcurrent);
		Assert.Same(waiterValue, newcomerValue);
	}

	// Reference-identity key that runs a one-shot callback the next time it is hashed.
	private sealed class HookedKey
	{
		public Action? OnNextHash { get; set; }

		public override int GetHashCode()
		{
			Action? callback = OnNextHash;
			OnNextHash = null;
			callback?.Invoke();
			return base.GetHashCode();
		}

		public override bool Equals(object? obj) => ReferenceEquals(this, obj);
	}

	private sealed class ManualTimeProvider : TimeProvider
	{
		private DateTimeOffset _utcNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		public List<ManualTimer> Timers { get; } = [];

		public override DateTimeOffset GetUtcNow() => _utcNow;

		public void Advance(TimeSpan delta) => _utcNow += delta;

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var timer = new ManualTimer(callback, state) { Period = period };
			Timers.Add(timer);
			return timer;
		}
	}

	// Fires only when the test says so, so sweeps are deterministic.
	private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
	{
		private int _disposeCount;

		public TimeSpan Period { get; set; }

		public int DisposeCount => Volatile.Read(ref _disposeCount);

		public void Fire() => callback(state);

		public bool Change(TimeSpan dueTime, TimeSpan period)
		{
			Period = period;
			return true;
		}

		public void Dispose() => Interlocked.Increment(ref _disposeCount);

		public ValueTask DisposeAsync()
		{
			Dispose();
			return ValueTask.CompletedTask;
		}
	}

	private static async Task WaitUntilAbsentAsync(MemoryAwareCache<string, object> cache, string key)
	{
		for (int attempt = 0; attempt < 100; attempt++)
		{
			if (!cache.TryGetValue(key, out _))
			{
				return;
			}

			await Task.Delay(25);
		}

		Assert.Fail($"Entry '{key}' was still present after the cleanup timer should have swept it.");
	}
}
