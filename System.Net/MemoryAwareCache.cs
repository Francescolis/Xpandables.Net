
/*******************************************************************************
 * Copyright (C) 2024 Kamersoft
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

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace System;

/// <summary>
/// Represents a thread-safe cache that stores values using weak references and automatically removes expired or
/// garbage-collected items based on configurable cleanup intervals and maximum item age.
/// </summary>
/// <remarks>The cache is designed to minimize memory usage by allowing items to be garbage collected when no
/// longer referenced elsewhere. The parameterless constructor sweeps collected entries every 5 minutes. A read never
/// returns an entry older than the maximum age (measured from insertion, not from the last read), and the sweep removes
/// such entries and collected ones. <see cref="GetOrAdd"/> runs the factory once per key under concurrent misses. The
/// cache is safe for concurrent access from multiple threads. After disposal, the cache should not be used.</remarks>
/// <typeparam name="TKey">The type of keys used to identify cached items. Keys must be non-nullable.</typeparam>
/// <typeparam name="TValue">The type of values stored in the cache. Values must be reference types.</typeparam>
public sealed class MemoryAwareCache<TKey, TValue> : IDisposable
	where TKey : notnull
	where TValue : class
{
	private static readonly TimeSpan s_defaultCleanupInterval = TimeSpan.FromMinutes(5);

	private readonly ConcurrentDictionary<TKey, WeakCacheEntry<TValue>> _cache = new();

	// One gate per key being built: concurrent misses of a key wait for the first factory run.
	private readonly ConcurrentDictionary<TKey, Lock> _gates = new();
	private readonly TimeProvider _timeProvider;
	private readonly ITimer? _cleanupTimer;
	private readonly TimeSpan _cleanupInterval;
	private readonly TimeSpan _maxAge;
	private int _cleanupRunning;
	private int _disposed;

	/// <summary>
	/// Initializes a cache that sweeps collected entries every 5 minutes; its entries do not expire by age.
	/// </summary>
	/// <param name="timeProvider">The time provider of the sweep timer and of the entries' ages;
	/// <see cref="TimeProvider.System"/> when <see langword="null"/>.</param>
	public MemoryAwareCache(TimeProvider? timeProvider = null)
		: this(s_defaultCleanupInterval, TimeSpan.Zero, timeProvider ?? TimeProvider.System)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MemoryAwareCache{TKey, TValue}"/> class with the specified cleanup
	/// interval and maximum item age, on the system clock.
	/// </summary>
	/// <param name="cleanupInterval">The interval of the sweep; <see cref="TimeSpan.Zero"/> or less disables it.</param>
	/// <param name="maxAge">The maximum age of an entry, checked on every read and by the sweep; <see cref="TimeSpan.Zero"/>
	/// or less: no age limit.</param>
	public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge)
		: this(cleanupInterval, maxAge, TimeProvider.System)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MemoryAwareCache{TKey, TValue}"/> class with the specified cleanup
	/// interval, maximum item age and time provider.
	/// </summary>
	/// <remarks>The <paramref name="timeProvider"/> creates the cleanup timer and supplies the current time used to
	/// stamp entries and measure their age, which lets tests drive expiry deterministically. Set
	/// <paramref name="cleanupInterval"/> to <see cref="TimeSpan.Zero"/> to disable the sweep: <paramref name="maxAge"/>
	/// still applies on every read.</remarks>
	/// <param name="cleanupInterval">The interval of the sweep; <see cref="TimeSpan.Zero"/> or less disables it.</param>
	/// <param name="maxAge">The maximum age of an entry, checked on every read and by the sweep; <see cref="TimeSpan.Zero"/>
	/// or less: no age limit.</param>
	/// <param name="timeProvider">The time provider used for the cleanup timer and for entry ages.</param>
	/// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is <see langword="null"/>.</exception>
	public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge, TimeProvider timeProvider)
	{
		ArgumentNullException.ThrowIfNull(timeProvider);

		_timeProvider = timeProvider;
		_cleanupInterval = cleanupInterval;
		_maxAge = maxAge;

		if (_cleanupInterval <= TimeSpan.Zero)
		{
			// Automatic cleanup disabled. Constructing a Timer with a zero period would not do this:
			// a zero due time fires the callback during construction (publishing 'this' to the thread
			// pool before the constructor completes) and a zero period is one-shot, so the timer would
			// never fire again.
			return;
		}

		// The timer is created stopped and started afterwards so the callback cannot observe a
		// partially constructed instance.
		_cleanupTimer = _timeProvider.CreateTimer(Cleanup, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		_ = _cleanupTimer.Change(_cleanupInterval, _cleanupInterval);
	}

	/// <summary>
	/// Retrieves the value associated with the specified key from the cache, or adds a new value if the key does not
	/// exist, its value was collected or it is older than the maximum age.
	/// </summary>
	/// <remarks>Concurrent misses of the same key run <paramref name="factory"/> once: the others wait for it and return
	/// its value. When the factory throws, the exception reaches its caller, nothing is stored and the next call runs the
	/// factory again. The factory runs under the key's lock (reentrant): it must not wait on another thread's call for the
	/// same key nor call <see cref="GetOrAdd"/> for the same key. <see cref="AddOrUpdate"/> is not coordinated with a running
	/// factory: the factory's value overwrites a value stored meanwhile.</remarks>
	/// <param name="key">The key of the value to retrieve or add.</param>
	/// <param name="factory">A function that generates a new value to add to the cache if the key does not exist. The function takes the key
	/// as a parameter and returns the value to be added.</param>
	/// <returns>The value associated with the specified key.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
	/// <exception cref="ObjectDisposedException">The cache has been disposed.</exception>
	public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
	{
		ArgumentNullException.ThrowIfNull(factory);
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		if (TryGetLive(key, out TValue? value))
		{
			return value;
		}

		// One factory run per key: a concurrent miss of the same key waits for it, then reads its value.
		Lock gate = _gates.GetOrAdd(key, static _ => new Lock());
		lock (gate)
		{
			if (TryGetLive(key, out value))
			{
				return value;
			}

			value = factory(key);

			// An unconditional write, not TryAdd: a collected or expired entry still occupies the key.
			_cache[key] = CreateEntry(value);

			// The gate goes only after a successful store: when the factory throws it stays, so the next callers share
			// it and their builds stay serialized.
			_ = _gates.TryRemove(new KeyValuePair<TKey, Lock>(key, gate));
			return value;
		}
	}

	/// <summary>
	/// Adds a value to the cache if the specified key does not exist, or updates the value associated with the key if
	/// it already exists.
	/// </summary>
	/// <remarks>If the key already exists in the cache, its value is replaced with the specified value. The
	/// cache stores values using weak references, which may allow them to be collected if no strong references exist
	/// elsewhere.</remarks>
	/// <param name="key">The key with which the specified value will be associated. Cannot be null.</param>
	/// <param name="value">The value to add or update in the cache. Cannot be null.</param>
	/// <returns>The value that was added or updated in the cache.</returns>
	public TValue AddOrUpdate(TKey key, TValue value)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		ArgumentNullException.ThrowIfNull(value);
		ArgumentNullException.ThrowIfNull(key);

		// A new entry, with its own weak reference: the cleanup removes an entry it inspected by that reference, so a
		// renewed one must not share it.
		_cache[key] = CreateEntry(value);
		return value;
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key from the cache.
	/// </summary>
	/// <param name="key">The key whose associated value is to be retrieved.</param>
	/// <param name="value">When this method returns, contains the value associated with the specified key, if it is found,
	/// alive and not older than the maximum age, and the cache is not disposed; otherwise, <see langword="null"/>.</param>
	/// <returns><see langword="true"/> if a live, unexpired value is found and the cache is not disposed; otherwise,
	/// <see langword="false"/>.</returns>
	public bool TryGetValue(TKey key, out TValue? value)
	{
		value = null;
		return !IsDisposed && TryGetLive(key, out value);
	}

	/// <summary>The live value of <paramref name="key"/>, unless its entry is older than the maximum age.</summary>
	private bool TryGetLive(TKey key, [NotNullWhen(true)] out TValue? value)
	{
		if (_cache.TryGetValue(key, out WeakCacheEntry<TValue> entry)
			&& (_maxAge <= TimeSpan.Zero || !entry.IsExpired(_maxAge, _timeProvider.GetUtcNow().UtcDateTime))
			&& entry.TryGetValue(out value))
		{
			return value is not null;
		}

		value = null;
		return false;
	}

	/// <summary>
	/// Removes all entries from the cache.
	/// </summary>
	/// <remarks>Clearing a disposed cache is a no-op, consistent with <see cref="TryGetValue"/>,
	/// which returns <see langword="false"/> rather than throwing after disposal.</remarks>
	public void Clear()
	{
		if (IsDisposed)
		{
			return;
		}

		_cache.Clear();
		_gates.Clear();
	}

	private void Cleanup(object? state)
	{
		// A sweep that overruns the interval must not overlap with the next one.
		if (IsDisposed || Interlocked.Exchange(ref _cleanupRunning, 1) == 1)
		{
			return;
		}

		try
		{
			List<KeyValuePair<TKey, WeakCacheEntry<TValue>>>? entriesToRemove = null;
			DateTime utcNow = _timeProvider.GetUtcNow().UtcDateTime;

			foreach (KeyValuePair<TKey, WeakCacheEntry<TValue>> kvp in _cache)
			{
				WeakCacheEntry<TValue> entry = kvp.Value;

				if (entry.IsExpired(_maxAge, utcNow) || !entry.TryGetValue(out _))
				{
					(entriesToRemove ??= []).Add(kvp);
				}
			}

			if (entriesToRemove is null)
			{
				return;
			}

			// Remove only the entry that was inspected: a writer may have stored a fresh entry for the same key
			// since the enumeration, and removing by key alone would delete it. The comparison is
			// WeakCacheEntry equality (same weak reference, or the same live target), so a fresh entry wrapping
			// the very same live value is still removed; that only costs a cache miss.
			foreach (KeyValuePair<TKey, WeakCacheEntry<TValue>> kvp in entriesToRemove)
			{
				_ = _cache.TryRemove(kvp);
			}
		}
		finally
		{
			_ = Interlocked.Exchange(ref _cleanupRunning, 0);
		}
	}

	/// <summary>
	/// Releases all resources used by the current instance of the class.
	/// </summary>
	/// <remarks>This method should be called when the instance is no longer needed to free up resources. 
	/// After calling this method, the instance is considered disposed and should not be used further.
	/// It is safe to call concurrently: only the first call releases the resources.</remarks>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 1)
		{
			return;
		}

		_cleanupTimer?.Dispose();
		_cache.Clear();
		_gates.Clear();
	}

	private bool IsDisposed => Volatile.Read(ref _disposed) == 1;

	private WeakCacheEntry<TValue> CreateEntry(TValue value) => new(value, _timeProvider.GetUtcNow().UtcDateTime);
}
