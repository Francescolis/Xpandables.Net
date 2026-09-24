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
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Primitives;

namespace System.Collections;

/// <summary>
/// A thread-safe variant of <see cref="ElementCollection"/> using <see cref="ConcurrentDictionary{TKey, TValue}"/> 
/// for safe concurrent access from multiple threads.
/// </summary>
/// <remarks>
/// <para>
/// Use this collection when <see cref="ElementCollection"/> values (headers, errors, extensions) are populated 
/// or accessed concurrently from multiple threads during request/response processing.
/// </para>
/// <para>
/// This collection trades some performance for thread safety. In single-threaded scenarios or when synchronization 
/// is handled externally, prefer the regular <see cref="ElementCollection"/>.
/// </para>
/// <para>
/// All operations are atomic and thread-safe. Value merging for duplicate keys follows the same semantics 
/// as <see cref="ElementCollection"/>.
/// </para>
/// </remarks>
[JsonConverter(typeof(ElementCollectionJsonConverterFactory))]
public sealed class ConcurrentElementCollection : IEnumerable<ElementEntry>, IReadOnlyCollection<ElementEntry>
{
	private readonly ConcurrentDictionary<string, ElementEntry> _entries;

	/// <summary>
	/// Gets a new, empty <see cref="ConcurrentElementCollection"/>.
	/// </summary>
	/// <remarks>
	/// Each access returns a distinct instance: the collection is mutable, and a shared instance
	/// would carry whatever the first caller added into every later "empty" collection.
	/// </remarks>
	public static ConcurrentElementCollection Empty => [];

	/// <summary>
	/// Gets the number of entries in the collection.
	/// </summary>
	public int Count => _entries.Count;

	/// <summary>
	/// Gets a value indicating whether this collection is empty.
	/// </summary>
	[JsonIgnore]
	public bool IsEmpty => _entries.IsEmpty;

	/// <summary>
	/// Initializes a new instance of <see cref="ConcurrentElementCollection"/>.
	/// </summary>
	public ConcurrentElementCollection()
	{
		// Same comparer as ElementCollection: HTTP header names are case-insensitive (RFC 9110), and
		// the two collections convert into each other.
		_entries = new ConcurrentDictionary<string, ElementEntry>(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Creates a new <see cref="ConcurrentElementCollection"/> with the specified key and values.
	/// </summary>
	public static ConcurrentElementCollection With(string key, params string[] values)
	{
		var collection = new ConcurrentElementCollection
		{
			{ key, values }
		};
		return collection;
	}

	/// <summary>
	/// Creates a new <see cref="ConcurrentElementCollection"/> with the specified key and value.
	/// </summary>
	public static ConcurrentElementCollection With(string key, string value)
	{
		var collection = new ConcurrentElementCollection
		{
			{ key, value }
		};
		return collection;
	}

	/// <summary>
	/// Creates a new <see cref="ConcurrentElementCollection"/> with the specified <see cref="ElementEntry"/>.
	/// </summary>
	public static ConcurrentElementCollection With(ElementEntry entry)
	{
		var collection = new ConcurrentElementCollection
		{
			entry
		};
		return collection;
	}

	/// <summary>
	/// Creates a new <see cref="ConcurrentElementCollection"/> with the specified list of <see cref="ElementEntry"/>.
	/// </summary>
	public static ConcurrentElementCollection With(IEnumerable<ElementEntry> entries)
	{
		var collection = new ConcurrentElementCollection();
		collection.AddRange(entries);
		return collection;
	}

	/// <summary>
	/// Creates a new <see cref="ConcurrentElementCollection"/> from a dictionary of key-value pairs.
	/// </summary>
	public static ConcurrentElementCollection FromDictionary(IReadOnlyDictionary<string, StringValues> dictionary)
	{
		ArgumentNullException.ThrowIfNull(dictionary);
		var collection = new ConcurrentElementCollection();
		foreach (KeyValuePair<string, StringValues> kvp in dictionary)
		{
			// Add merges: a case-sensitive source can hold keys differing only in case.
			collection.Add(new ElementEntry(kvp.Key, kvp.Value));
		}
		return collection;
	}

	/// <summary>
	/// Gets all keys in the collection.
	/// </summary>
	/// <remarks>
	/// Enumerated from the dictionary rather than through <see cref="ConcurrentDictionary{TKey, TValue}.Keys"/>,
	/// which takes every lock and copies the keys.
	/// </remarks>
	public IEnumerable<string> Keys => _entries.Select(static pair => pair.Key);

	/// <summary>
	/// Gets all values in the collection.
	/// </summary>
	public IEnumerable<StringValues> Values => _entries.Select(static pair => pair.Value.Values);

	/// <summary>
	/// Attempts to get the value associated with the specified key.
	/// </summary>
	public bool TryGetValue(string key, [NotNullWhen(true)] out ElementEntry? entry)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return _entries.TryGetValue(key, out entry);
	}

	/// <summary>
	/// Attempts to retrieve the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element entry to retrieve.</param>
	/// <returns>The element entry if found; otherwise, <see langword="null"/>.</returns>
	public ElementEntry? TryGetValue(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return _entries.TryGetValue(key, out ElementEntry? entry) ? entry : null;
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection. 
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new entry.
	/// </summary>
	public void Add(ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentException.ThrowIfNullOrEmpty(entry.Key);

		_entries.AddOrUpdate(
			entry.Key,
			static (_, added) => added,
			static (_, existingEntry, added) => Merge(existingEntry, added),
			entry);
	}

	/// <summary>
	/// The merge rule of <see cref="ElementCollection.Add(ElementEntry)"/>: values are appended only
	/// when there are some and they are not the values already held, so re-adding a header does not
	/// duplicate it.
	/// </summary>
	private static ElementEntry Merge(ElementEntry existing, ElementEntry added) =>
		added.Values.Count == 0 || existing.Values.SequenceEqual(added.Values)
			? existing
			: existing with { Values = StringValues.Concat(existing.Values, added.Values) };

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection with the specified key and values.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(string key, params string[] values) => Add(new ElementEntry(key, values));

	/// <summary>
	/// Adds a single value to an existing key or creates a new entry if the key doesn't exist.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(string key, string value) => Add(new ElementEntry(key, value));

	/// <summary>
	/// Adds a range of key-value pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	public void AddRange(IReadOnlyDictionary<string, string> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		foreach (KeyValuePair<string, string> kvp in values)
		{
			Add(kvp.Key, kvp.Value);
		}
	}

	/// <summary>
	/// Adds a range of key-StringValues pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	public void AddRange(IReadOnlyDictionary<string, StringValues> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		foreach (KeyValuePair<string, StringValues> kvp in values)
		{
			Add(new ElementEntry(kvp.Key, kvp.Value));
		}
	}

	/// <summary>
	/// Adds a range of ElementEntry objects to the collection.
	/// If an entry with the same key already exists, it merges the values.
	/// </summary>
	public void AddRange(IEnumerable<ElementEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);

		foreach (ElementEntry entry in entries)
		{
			Add(entry);
		}
	}

	/// <summary>
	/// Removes the <see cref="ElementEntry"/> with the specified key from the collection.
	/// </summary>
	public bool Remove(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return _entries.TryRemove(key, out _);
	}

	/// <summary>
	/// Removes all entries from the collection.
	/// </summary>
	public void Clear()
	{
		_entries.Clear();
	}

	/// <summary>
	/// Determines whether the collection contains an entry with the specified key.
	/// </summary>
	public bool ContainsKey(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return _entries.ContainsKey(key);
	}

	/// <summary>
	/// Merges the entries from the specified <see cref="ConcurrentElementCollection"/> into this collection.
	/// </summary>
	public void Merge(ConcurrentElementCollection other)
	{
		ArgumentNullException.ThrowIfNull(other);

		foreach (ElementEntry entry in other)
		{
			Add(entry);
		}
	}

	/// <summary>
	/// Merges the entries from the specified <see cref="ElementCollection"/> into this collection.
	/// </summary>
	public void Merge(ElementCollection other)
	{
		foreach (ElementEntry entry in other)
		{
			Add(entry);
		}
	}

	/// <summary>
	/// Returns an enumerator that iterates through the collection.
	/// </summary>
	/// <remarks>
	/// The enumeration is lock-free and does not represent a moment-in-time snapshot: entries added or
	/// removed while it runs may or may not be observed.
	/// </remarks>
	public IEnumerator<ElementEntry> GetEnumerator()
	{
		foreach (KeyValuePair<string, ElementEntry> pair in _entries)
		{
			yield return pair.Value;
		}
	}

	System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
	{
		return GetEnumerator();
	}

	/// <summary>
	/// Determines whether two <see cref="ConcurrentElementCollection"/> instances are equal.
	/// </summary>
	public override bool Equals(object? obj)
	{
		if (obj is not ConcurrentElementCollection other)
		{
			return false;
		}

		if (ReferenceEquals(this, other))
		{
			return true;
		}

		if (Count != other.Count)
		{
			return false;
		}

		// By key, not by enumeration order: two dictionaries holding the same entries do not
		// necessarily enumerate them in the same order.
		foreach (KeyValuePair<string, ElementEntry> pair in _entries)
		{
			if (!other._entries.TryGetValue(pair.Key, out ElementEntry? otherEntry)
				|| !pair.Value.Values.SequenceEqual(otherEntry.Values))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Returns a hash code for this instance.
	/// </summary>
	/// <remarks>
	/// Consistent with <see cref="Equals(object?)"/>: keys hashed case-insensitively, entries combined
	/// with a commutative sum so that enumeration order does not matter. The collection is mutable;
	/// do not use it as a key in a hashed collection while it may change.
	/// </remarks>
	public override int GetHashCode()
	{
		int hash = 0;
		int count = 0;
		foreach (KeyValuePair<string, ElementEntry> pair in _entries)
		{
			var entryHash = new HashCode();
			entryHash.Add(pair.Key, StringComparer.OrdinalIgnoreCase);
			StringValues values = pair.Value.Values;
			for (int i = 0; i < values.Count; i++)
			{
				entryHash.Add(values[i], StringComparer.Ordinal);
			}

			hash = unchecked(hash + entryHash.ToHashCode());
			count++;
		}

		return HashCode.Combine(count, hash);
	}

	/// <summary>
	/// Converts the collection to a standard <see cref="ElementCollection"/> for compatibility.
	/// </summary>
	public ElementCollection ToElementCollection()
	{
		return ElementCollection.With(_entries.Values);
	}
}
