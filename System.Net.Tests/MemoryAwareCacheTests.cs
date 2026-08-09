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
        // Documented contract: a zero interval disables automatic cleanup and maxAge is ignored.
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
