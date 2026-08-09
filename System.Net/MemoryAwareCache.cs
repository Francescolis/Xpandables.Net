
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

namespace System;

/// <summary>
/// Represents a thread-safe cache that stores values using weak references and automatically removes expired or
/// garbage-collected items based on configurable cleanup intervals and maximum item age.
/// </summary>
/// <remarks>The cache is designed to minimize memory usage by allowing items to be garbage collected when no
/// longer referenced elsewhere. Items are periodically cleaned up according to the specified cleanup interval and
/// maximum age, which is measured from insertion rather than from the last read. The cache is safe for concurrent
/// access from multiple threads. After disposal, the cache should not be used.</remarks>
/// <typeparam name="TKey">The type of keys used to identify cached items. Keys must be non-nullable.</typeparam>
/// <typeparam name="TValue">The type of values stored in the cache. Values must be reference types.</typeparam>
public sealed class MemoryAwareCache<TKey, TValue> : IDisposable
	where TKey : notnull
	where TValue : class
{
	private readonly ConcurrentDictionary<TKey, WeakCacheEntry<TValue>> _cache = new();
	private readonly Timer? _cleanupTimer;
	private readonly TimeSpan _cleanupInterval;
	private readonly TimeSpan _maxAge;
	private int _cleanupRunning;
	private volatile bool _disposed;

	/// <summary>
	/// Initializes a new instance of the <see cref="MemoryAwareCache{TKey, TValue}"/> class with the specified cleanup interval and
	/// maximum item age.
	/// </summary>
	/// <remarks>The cache uses a timer to periodically clean up expired items based on the specified
	/// <paramref name="cleanupInterval"/>. Items older than the specified <paramref name="maxAge"/> will be removed
	/// during cleanup.
	/// <para>Set <paramref name="cleanupInterval"/> to <see cref="TimeSpan.Zero"/> to disable automatic cleanup. In this case,
	/// <paramref name="maxAge"/> is ignored and items are never removed from the cache.</para>
	/// </remarks>
	/// <param name="cleanupInterval">The interval at which the cache performs cleanup operations to remove expired items.</param>
	/// <param name="maxAge">The maximum age an item can remain in the cache before it is considered expired and eligible for removal.</param>
	public MemoryAwareCache(TimeSpan cleanupInterval = default, TimeSpan maxAge = default)
	{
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
		_cleanupTimer = new Timer(Cleanup, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		_ = _cleanupTimer.Change(_cleanupInterval, _cleanupInterval);
	}

	/// <summary>
	/// Retrieves the value associated with the specified key from the cache, or adds a new value if the key does not
	/// exist.
	/// </summary>
	/// <remarks>If the key already exists in the cache, the existing value is returned. Otherwise, the
	/// <paramref name="factory"/>  function is invoked to create a new value, which is then added to the cache and
	/// returned.</remarks>
	/// <param name="key">The key of the value to retrieve or add.</param>
	/// <param name="factory">A function that generates a new value to add to the cache if the key does not exist. The function takes the key
	/// as a parameter and returns the value to be added.</param>
	/// <returns>The value associated with the specified key. If the cache has been disposed, returns <see langword="null"/>.</returns>
	public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
	{
		ArgumentNullException.ThrowIfNull(factory);
		ObjectDisposedException.ThrowIf(_disposed, this);

		if (_cache.TryGetValue(key, out WeakCacheEntry<TValue> entry)
			&& entry.TryGetValue(out TValue? existingValue))
		{
			return existingValue!;
		}

		TValue newValue = factory(key);

		// An unconditional write, not TryAdd: when the previous value has been collected its dead
		// entry still occupies the key, and TryAdd would fail silently and leave it there — so every
		// later call would re-invoke the factory while TryGetValue kept missing.
		//
		// The compare-and-swap overloads (AddOrUpdate/TryUpdate) cannot be used here. They compare the
		// existing entry using EqualityComparer<WeakCacheEntry<TValue>>, and a collected entry is not
		// equal to itself, so the comparison never succeeds and the retry loop spins forever.
		_cache[key] = new WeakCacheEntry<TValue>(newValue);

		// A concurrent caller may have won the race with a different instance; return whatever is
		// authoritative so every caller observes the same value.
		return _cache.TryGetValue(key, out WeakCacheEntry<TValue> stored)
			&& stored.TryGetValue(out TValue? storedValue)
			? storedValue!
			: newValue;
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
		ObjectDisposedException.ThrowIf(_disposed, this);
		ArgumentNullException.ThrowIfNull(value);
		ArgumentNullException.ThrowIfNull(key);

		_ = _cache.AddOrUpdate(key, new WeakCacheEntry<TValue>(value), (_, __) => new WeakCacheEntry<TValue>(value));
		return value;
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key from the cache.
	/// </summary>
	/// <param name="key">The key whose associated value is to be retrieved.</param>
	/// <param name="value">When this method returns, contains the value associated with the specified key,  if the key is found and the
	/// cache is not disposed; otherwise, <see langword="null"/>. This parameter is passed uninitialized.</param>
	/// <returns><see langword="true"/> if the key is found and the cache is not disposed;  otherwise, <see langword="false"/>.</returns>
	public bool TryGetValue(TKey key, out TValue? value)
	{
		value = null;
		return !_disposed
			&& _cache.TryGetValue(key, out WeakCacheEntry<TValue> entry)
			&& entry.TryGetValue(out value);
	}

	/// <summary>
	/// Removes all entries from the cache.
	/// </summary>
	/// <remarks>Clearing a disposed cache is a no-op, consistent with <see cref="TryGetValue"/>,
	/// which returns <see langword="false"/> rather than throwing after disposal.</remarks>
	public void Clear()
	{
		if (_disposed)
		{
			return;
		}

		_cache.Clear();
	}

	private void Cleanup(object? state)
	{
		// A sweep that overruns the interval must not overlap with the next one.
		if (_disposed || Interlocked.Exchange(ref _cleanupRunning, 1) == 1)
		{
			return;
		}

		try
		{
			List<TKey>? keysToRemove = null;

			foreach (KeyValuePair<TKey, WeakCacheEntry<TValue>> kvp in _cache)
			{
				WeakCacheEntry<TValue> entry = kvp.Value;

				// Remove if expired or garbage collected
				if (entry.IsExpired(_maxAge) || !entry.TryGetValue(out _))
				{
					(keysToRemove ??= []).Add(kvp.Key);
				}
			}

			if (keysToRemove is null)
			{
				return;
			}

			foreach (TKey key in keysToRemove)
			{
				_ = _cache.TryRemove(key, out _);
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
	/// After calling this method, the instance is considered disposed and should not be used further.</remarks>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		_cleanupTimer?.Dispose();
		_cache.Clear();
	}
}
