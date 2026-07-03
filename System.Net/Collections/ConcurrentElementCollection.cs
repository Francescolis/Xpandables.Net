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
	/// Gets an empty <see cref="ConcurrentElementCollection"/>.
	/// </summary>
	public static ConcurrentElementCollection Empty { get; } = [];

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
		_entries = new ConcurrentDictionary<string, ElementEntry>(StringComparer.Ordinal);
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
			collection.AddInternal(new ElementEntry(kvp.Key, kvp.Value));
		}
		return collection;
	}

	/// <summary>
	/// Gets all keys in the collection.
	/// </summary>
	public IEnumerable<string> Keys => _entries.Keys;

	/// <summary>
	/// Gets all values in the collection.
	/// </summary>
	public IEnumerable<StringValues> Values => _entries.Values.Select(e => e.Values);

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
			entry,
			(_, existingEntry) => existingEntry with
			{
				Values = StringValues.Concat(existingEntry.Values, entry.Values)
			});
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void AddInternal(ElementEntry entry)
	{
		_entries.TryAdd(entry.Key, entry);
	}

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
	public IEnumerator<ElementEntry> GetEnumerator()
	{
		return _entries.Values.GetEnumerator();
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

		if (Count != other.Count)
		{
			return false;
		}

		return _entries.SequenceEqual(other._entries);
	}

	/// <summary>
	/// Returns a hash code for this instance.
	/// </summary>
	public override int GetHashCode()
	{
		return HashCode.Combine(_entries.Count, string.Concat(_entries.Keys));
	}

	/// <summary>
	/// Converts the collection to a standard <see cref="ElementCollection"/> for compatibility.
	/// </summary>
	public ElementCollection ToElementCollection()
	{
		return ElementCollection.With(_entries.Values);
	}
}
