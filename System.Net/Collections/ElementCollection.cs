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
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Primitives;

namespace System.Collections;

/// <summary>
/// Represents a collection of ElementEntry objects, allowing for addition, removal, and merging of entries. 
/// Provides methods to create, clear, and convert the collection with optimized performance for .NET 10.
/// </summary>
/// <remarks>
/// <para>
/// This collection provides O(1) lookup performance through internal indexing and is optimized
/// for scenarios where entries are frequently accessed by key. All mutating operations ensure consistency
/// and merge values when duplicate keys are encountered. Keys are compared case-insensitively
/// (<see cref="StringComparer.OrdinalIgnoreCase"/>), as HTTP header names are.
/// </para>
/// <para>
/// The struct wraps reference-typed storage: copying an <see cref="ElementCollection"/> value shares
/// its entries. Use <see cref="Copy"/> for an independent collection. An instance is not safe for
/// concurrent mutation; use <see cref="ConcurrentElementCollection"/> when several threads write.
/// </para>
/// </remarks>
[JsonConverter(typeof(ElementCollectionJsonConverterFactory))]
public readonly record struct ElementCollection : IEnumerable<ElementEntry>, IReadOnlyCollection<ElementEntry>
{
	private readonly List<ElementEntry> _entries;
	private readonly Dictionary<string, int>? _keyIndex;

	/// <summary>
	/// Gets a new, empty <see cref="ElementCollection"/>.
	/// </summary>
	/// <remarks>
	/// Each access returns a distinct instance. A single shared instance would be written into by
	/// the first caller that adds to the collection it received, and every later "empty" collection
	/// in the process would carry that entry.
	/// </remarks>
	public static ElementCollection Empty => new();

	/// <summary>
	/// Gets the number of entries in the collection.
	/// </summary>
	public int Count => _entries?.Count ?? 0;

	/// <summary>
	/// Gets a value indicating whether this collection is empty.
	/// </summary>
	[JsonIgnore]
	public bool IsEmpty => Count == 0;

	/// <summary>  
	/// Creates a new <see cref="ElementCollection"/> with the specified key and values.  
	/// </summary>  
	/// <param name="key">The key of the element to add.</param>  
	/// <param name="values">The values of the element to add.</param>  
	/// <returns>A new <see cref="ElementCollection"/> with the specified key and values.</returns>  
	public static ElementCollection With(string key, params string[] values) => new(key, values);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified key and value.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="value">The value of the element to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified key and value.</returns>
	public static ElementCollection With(string key, string value) => new(key, value);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified <see cref="ElementEntry"/>.
	/// </summary>
	/// <param name="entry">The <see cref="ElementEntry"/> to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified <see cref="ElementEntry"/>.</returns>
	public static ElementCollection With(ElementEntry entry) => new(entry);

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> with the specified list of <see cref="ElementEntry"/>.
	/// </summary>
	/// <param name="entries">The list of <see cref="ElementEntry"/> to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified list of <see cref="ElementEntry"/>.</returns>
	public static ElementCollection With(IEnumerable<ElementEntry> entries) => [.. entries];

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> from a dictionary of key-value pairs.
	/// </summary>
	/// <param name="dictionary">The dictionary to convert to an ElementCollection.</param>
	/// <returns>A new <see cref="ElementCollection"/> containing the dictionary entries.</returns>
	public static ElementCollection FromDictionary(IReadOnlyDictionary<string, StringValues> dictionary)
	{
		ArgumentNullException.ThrowIfNull(dictionary);
		var collection = new ElementCollection(dictionary.Count);
		foreach (KeyValuePair<string, StringValues> kvp in dictionary)
		{
			// Add, not AddInternal: a case-sensitive source dictionary can hold keys that differ only in
			// case, which this collection must merge rather than store twice under one index slot.
			collection.Add(new ElementEntry(kvp.Key, kvp.Value));
		}
		return collection;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="ElementCollection"/> struct.
	/// </summary>
	public ElementCollection()
	{
		_entries = [];
		// OrdinalIgnoreCase, not Ordinal: the collection's primary cargo is HTTP header entries,
		// whose names are case-insensitive by RFC 9110. The distinction is invisible against
		// Kestrel, which echoes the casing the server wrote - and fatal behind any Go-based
		// reverse proxy (Caddy, Traefik), which canonicalises "ReturnToken" to "Returntoken" on
		// HTTP/1.1 and to "returntoken" on HTTP/2. An Ordinal index made every such lookup miss,
		// so a client behind the proxy read null headers from responses that carried them.
		// Add() merges through this index, so a collection can never hold two keys differing
		// only in case - which keeps ToDictionary conversions collision-free.
		_keyIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="ElementCollection"/> struct with the specified capacity.
	/// </summary>
	/// <param name="capacity">The initial capacity of the collection.</param>
	private ElementCollection(int capacity)
	{
		_entries = new List<ElementEntry>(capacity);
		// Same comparer as the parameterless constructor - see the comment there.
		_keyIndex = new Dictionary<string, int>(capacity, StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Gets the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element to get.</param>
	/// <returns>The <see cref="ElementEntry"/> associated with the specified key, or <c>null</c> if the key is not found.</returns>
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
	public ElementEntry? this[string key]
	{
		get
		{
			ArgumentException.ThrowIfNullOrEmpty(key);
			return TryGetEntry(key, out ElementEntry? entry) ? entry : null;
		}
	}

	/// <summary>
	/// Tries to get the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key to locate.</param>
	/// <param name="entry">When this method returns, contains the entry associated with the specified key, if the key is found; otherwise, the default value.</param>
	/// <returns><c>true</c> if the collection contains an entry with the specified key; otherwise, <c>false</c>.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool TryGetEntry(string key, [NotNullWhen(true)] out ElementEntry? entry)
	{
		if (_keyIndex?.TryGetValue(key, out int index) == true && index < _entries.Count)
		{
			entry = _entries[index];
			return true;
		}

		entry = default;
		return false;
	}

	/// <summary>
	/// Attempts to get the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element entry to get.</param>
	/// <returns>The element entry if found; otherwise, <see langword="null"/>.</returns>
	public ElementEntry? TryGetEntry(string key) =>
		TryGetEntry(key, out ElementEntry? entry) ? entry : null;

	/// <summary>
	/// Gets the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the entry to retrieve.</param>
	/// <returns>The element entry associated with the specified key.</returns>
	/// <exception cref="KeyNotFoundException">The specified key was not found in the collection.</exception>
	public ElementEntry GetEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry))
		{
			return entry;
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the string value associated with the specified key.
	/// </summary>
	/// <param name="key">The key to look up.</param>
	/// <returns>The string value if found and available; otherwise, <see langword="null"/>.</returns>
	public string? TryGetStringEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return TryGetEntry(key, out ElementEntry? entry) && entry.Values.Count > 0 ? entry.Values.ToString() : null;
	}

	/// <summary>
	/// Gets the string values associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the values to get.</param>
	/// <returns>The string values associated with the key, or <see cref="StringValues.Empty"/> if the key is not found.</returns>
	public StringValues TryGetStringValues(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		return TryGetEntry(key, out ElementEntry? entry) ? entry.Values : StringValues.Empty;
	}

	/// <summary>
	/// Gets the string values associated with the specified key.
	/// </summary>
	/// <param name="key">The key to retrieve values for.</param>
	/// <returns>The string values associated with the key.</returns>
	/// <exception cref="KeyNotFoundException">The specified key was not found in the collection.</exception>
	public StringValues GetStringValues(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry))
		{
			return entry.Values;
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Gets the string representation of the values associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the entry to retrieve.</param>
	/// <returns>The string representation of the values associated with the key.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public string GetStringEntry(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (TryGetEntry(key, out ElementEntry? entry) && entry.Values.Count > 0)
		{
			return entry.Values.ToString();
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key and converts it to the specified type.
	/// </summary>
	/// <typeparam name="TValue">The type to convert the value to.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The function used to convert the string value to <typeparamref name="TValue"/>.</param>
	/// <returns>The converted value if the key exists; otherwise, the default value of <typeparamref name="TValue"/>.</returns>
	[return: MaybeNull]
	public TValue TryGetValue<TValue>(string key, Converter<string, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringEntry(key) is string value)
		{
			return converter(value);
		}

		return default;
	}

	/// <summary>
	/// Gets the value associated with the specified key and converts it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type to convert the value to.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The converter function to transform the string value.</param>
	/// <returns>The converted value of type <typeparamref name="TValue"/>.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public TValue GetValue<TValue>(string key, Converter<string, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringEntry(key) is string value)
		{
			return converter(value);
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Attempts to retrieve the value associated with the specified key and convert it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to convert to.</typeparam>
	/// <param name="key">The key to retrieve the value for.</param>
	/// <param name="converter">The function to convert the string values to the target type.</param>
	/// <returns>The converted value if the key exists and has values; otherwise, the default value of <typeparamref
	/// name="TValue"/>.</returns>
	[return: MaybeNull]
	public TValue TryGetValue<TValue>(string key, Converter<StringValues, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringValues(key) is StringValues values && values.Count > 0)
		{
			return converter(values);
		}

		return default;
	}

	/// <summary>
	/// Retrieves the value associated with the specified key and converts it using the provided converter.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to return.</typeparam>
	/// <param name="key">The key of the value to retrieve.</param>
	/// <param name="converter">The function used to convert the string values to the desired type.</param>
	/// <returns>The converted value associated with the specified key.</returns>
	/// <exception cref="KeyNotFoundException">The key was not found in the collection.</exception>
	public TValue GetValue<TValue>(string key, Converter<StringValues, TValue> converter)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		ArgumentNullException.ThrowIfNull(converter);

		if (TryGetStringValues(key) is StringValues values && values.Count > 0)
		{
			return converter(values);
		}

		throw new KeyNotFoundException($"The specified key '{key}' was not found in the collection.");
	}

	/// <summary>
	/// Determines whether the collection contains an entry with the specified key.
	/// </summary>
	/// <param name="key">The key to locate.</param>
	/// <returns><c>true</c> if the collection contains an entry with the specified key; otherwise, <c>false</c>.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool ContainsKey(string key) => _keyIndex?.ContainsKey(key) == true;

	/// <summary>
	/// Gets all keys in the collection.
	/// </summary>
	/// <returns>An enumerable of all keys in the collection.</returns>
	public IEnumerable<string> Keys => _entries?.Select(e => e.Key) ?? [];

	/// <summary>
	/// Gets all values in the collection.
	/// </summary>
	/// <returns>An enumerable of all StringValues in the collection.</returns>
	public IEnumerable<StringValues> Values => _entries?.Select(e => e.Values) ?? [];

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection. 
	/// If an entry with the same key already exists,
	/// it merges the values of the existing entry with the new entry only if they are not already present.
	/// </summary>
	/// <param name="entry">The <see cref="ElementEntry"/> to add.</param>
	/// <exception cref="ArgumentException">Thrown when the entry key is null or empty.</exception>
	public void Add(ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentException.ThrowIfNullOrEmpty(entry.Key);
		ThrowIfUninitialized();

		if (_keyIndex!.TryGetValue(entry.Key, out int existingIndex))
		{
			// Merge with existing entry
			ElementEntry existingEntry = _entries[existingIndex];
			// Merge only if the new values are not already present in the existing entry to avoid duplicates
			if (entry.Values.Count > 0 && !existingEntry.Values.SequenceEqual(entry.Values))
			{
				ElementEntry mergedEntry = existingEntry with { Values = StringValues.Concat(existingEntry.Values, entry.Values) };
				_entries[existingIndex] = mergedEntry;
			}
		}
		else
		{
			AddInternal(entry);
		}
	}

	/// <summary>
	/// <see langword="default"/>(<see cref="ElementCollection"/>) has no storage: it reads as empty,
	/// but writing to it would dereference null. Fail with an explanation instead.
	/// </summary>
	private void ThrowIfUninitialized()
	{
		if (_entries is null)
		{
			throw new InvalidOperationException(
				$"This {nameof(ElementCollection)} is the default value of the struct and has no storage. " +
				$"Create one with 'new {nameof(ElementCollection)}()' or '{nameof(ElementCollection)}.{nameof(Empty)}' before adding entries.");
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void AddInternal(ElementEntry entry)
	{
		int index = _entries.Count;
		_entries.Add(entry);
		_keyIndex![entry.Key] = index;
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection with the specified key and values.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="values">The values of the element to add.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(string key, params string[] values) => Add(new ElementEntry(key, values));

	/// <summary>
	/// Adds a single value to an existing key or creates a new entry if the key doesn't exist.
	/// </summary>
	/// <param name="key">The key of the element.</param>
	/// <param name="value">The single value to add.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Add(string key, string value) => Add(new ElementEntry(key, value));

	/// <summary>
	/// Adds a range of key-value pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="values">The dictionary of key-value pairs to add.</param>
	public void AddRange(IReadOnlyDictionary<string, string> values)
	{
		ArgumentNullException.ThrowIfNull(values);
		ThrowIfUninitialized();

		_entries.EnsureCapacity(_entries.Count + values.Count);

		foreach (KeyValuePair<string, string> kvp in values)
		{
			Add(kvp.Key, kvp.Value);
		}
	}

	/// <summary>
	/// Adds a range of key-StringValues pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="values">The dictionary of key-StringValues pairs to add.</param>
	public void AddRange(IReadOnlyDictionary<string, StringValues> values)
	{
		ArgumentNullException.ThrowIfNull(values);
		ThrowIfUninitialized();

		_entries.EnsureCapacity(_entries.Count + values.Count);

		foreach (KeyValuePair<string, StringValues> kvp in values)
		{
			Add(new ElementEntry(kvp.Key, kvp.Value));
		}
	}

	/// <summary>
	/// Adds a range of ElementEntry objects to the collection.
	/// If an entry with the same key already exists, it merges the values.
	/// </summary>
	/// <param name="entries">The entries to add.</param>
	public void AddRange(IEnumerable<ElementEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);
		ThrowIfUninitialized();

		if (entries is ICollection<ElementEntry> collection)
		{
			_entries.EnsureCapacity(_entries.Count + collection.Count);
		}

		foreach (ElementEntry entry in entries)
		{
			Add(entry);
		}
	}

	/// <summary>
	/// Removes the <see cref="ElementEntry"/> with the specified key from the collection.
	/// </summary>
	/// <param name="key">The key of the element to remove.</param>
	/// <returns><c>true</c> if the element was successfully removed; otherwise, <c>false</c>.</returns>
	public bool Remove(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);

		if (_keyIndex?.TryGetValue(key, out int index) == true)
		{
			_entries.RemoveAt(index);
			_keyIndex.Remove(key);

			// Rebuild index for items after removed index
			RebuildIndexFrom(index);
			return true;
		}

		return false;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void RebuildIndexFrom(int startIndex)
	{
		for (int i = startIndex; i < _entries.Count; i++)
		{
			_keyIndex![_entries[i].Key] = i;
		}
	}

	/// <summary>
	/// Merges the specified <see cref="ElementCollection"/> with the current collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new entry.
	/// </summary>
	/// <param name="collection">The <see cref="ElementCollection"/> to merge with the current collection.</param>
	public void Merge(ElementCollection collection)
	{
		if (collection.IsEmpty)
		{
			return;
		}

		ThrowIfUninitialized();
		_entries.EnsureCapacity(_entries.Count + collection.Count);

		foreach (ElementEntry entry in collection)
		{
			Add(entry);
		}
	}

	/// <summary>  
	/// Clears all the entries from the collection.  
	/// </summary>  
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Clear()
	{
		_entries?.Clear();
		_keyIndex?.Clear();
	}

	/// <summary>
	/// Creates a shallow copy of the current collection.
	/// </summary>
	/// <returns>A new <see cref="ElementCollection"/> that is a copy of the current collection.</returns>
	public ElementCollection Copy()
	{
		if (IsEmpty)
		{
			return new ElementCollection();
		}

		var copy = new ElementCollection(_entries.Count);
		foreach (ElementEntry entry in _entries)
		{
			copy.AddInternal(entry);
		}
		return copy;
	}

	/// <inheritdoc/>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public IEnumerator<ElementEntry> GetEnumerator() => (_entries ?? []).GetEnumerator();

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	/// <summary>
	/// Determines whether the specified ElementCollection is equal to the current collection.
	/// Two collections are equal if they contain the same entries with the same keys and values.
	/// </summary>
	public bool Equals(ElementCollection other)
	{
		// Both empty
		if (IsEmpty && other.IsEmpty)
		{
			return true;
		}

		// Different counts
		if (Count != other.Count)
		{
			return false;
		}

		// Compare entries by keys and values
		foreach (ElementEntry entry in this)
		{
			if (!other.TryGetEntry(entry.Key, out ElementEntry? otherEntry))
			{
				return false;
			}

			if (!entry.Values.SequenceEqual(otherEntry.Values))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Returns the hash code for this collection.
	/// </summary>
	/// <remarks>
	/// Consistent with <see cref="Equals(ElementCollection)"/>: keys are hashed case-insensitively and
	/// entries are combined with a commutative sum, so two collections holding the same entries in a
	/// different order, or under keys differing only in case, hash alike.
	/// </remarks>
	public override int GetHashCode()
	{
		if (IsEmpty)
		{
			return 0;
		}

		int hash = 0;
		foreach (ElementEntry entry in _entries)
		{
			var entryHash = new HashCode();
			entryHash.Add(entry.Key, StringComparer.OrdinalIgnoreCase);
			StringValues values = entry.Values;
			for (int i = 0; i < values.Count; i++)
			{
				entryHash.Add(values[i], StringComparer.Ordinal);
			}

			hash = unchecked(hash + entryHash.ToHashCode());
		}

		return HashCode.Combine(Count, hash);
	}

	internal ElementCollection(ElementEntry entry) : this(1)
	{
		AddInternal(entry);
	}

	internal ElementCollection(string key, params string[] values)
		: this(new ElementEntry(key, values))
	{
	}

	[JsonConstructor]
	internal ElementCollection(IEnumerable<ElementEntry> entries) : this()
	{
		if (entries is not null)
		{
			if (entries is ICollection<ElementEntry> collection)
			{
				_entries.EnsureCapacity(collection.Count);
			}

			foreach (ElementEntry entry in entries)
			{
				Add(entry);
			}
		}
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the <see cref="ElementCollection"/>.
	/// </summary>
	/// <param name="collection">The collection to which the entry will be added.</param>
	/// <param name="entry">The entry to add to the collection.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry added.</returns>
	public static ElementCollection operator +(ElementCollection collection, ElementEntry entry)
	{
		ElementCollection result = collection.Copy();
		result.Add(entry);
		return result;
	}

	/// <summary>
	/// Merges two <see cref="ElementCollection"/> instances.
	/// </summary>
	/// <param name="left">The first collection to merge.</param>
	/// <param name="right">The second collection to merge.</param>
	/// <returns>A new <see cref="ElementCollection"/> that contains the entries from both collections.</returns>
	public static ElementCollection operator +(ElementCollection left, ElementCollection right)
	{
		if (left.IsEmpty)
		{
			return right.Copy();
		}

		if (right.IsEmpty)
		{
			return left.Copy();
		}

		ElementCollection result = left.Copy();
		result.Merge(right);
		return result;
	}

	/// <summary>
	/// Removes the <see cref="ElementEntry"/> with the specified key from the collection.
	/// </summary>
	/// <param name="collection">The collection from which to remove the entry.</param>
	/// <param name="key">The key of the entry to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, string key)
	{
		ElementCollection result = collection.Copy();
		result.Remove(key);
		return result;
	}

	/// <summary>
	/// Removes the specified <see cref="ElementEntry"/> from the collection.
	/// </summary>
	/// <param name="collection">The collection from which to remove the entry.</param>
	/// <param name="entry">The entry to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ElementCollection result = collection.Copy();
		result.Remove(entry.Key);
		return result;
	}

	/// <summary>
	/// Removes the specified <see cref="ElementEntry"/> objects from the collection.
	/// </summary>
	/// <param name="left">The collection from which to remove the entries.</param>
	/// <param name="right">The collection containing the entries to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entries removed.</returns>
	public static ElementCollection operator -(ElementCollection left, ElementCollection right) =>
		Subtract(left, right);

	/// <summary>
	/// Converts an ElementCollection into a ReadOnlyDictionary with string keys and StringValues.
	/// </summary>
	/// <param name="collection">Holds a collection of entries that are transformed into a dictionary format.</param>
	public static implicit operator ReadOnlyDictionary<string, StringValues>(ElementCollection collection)
	{
		// Same comparer as the collection's own index: a dictionary built from HTTP headers must keep
		// answering lookups whatever casing a proxy gave the names.
		if (collection.IsEmpty)
		{
			return new ReadOnlyDictionary<string, StringValues>(new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase));
		}

		var dict = new Dictionary<string, StringValues>(collection.Count, StringComparer.OrdinalIgnoreCase);
		foreach (ElementEntry entry in collection._entries)
		{
			dict[entry.Key] = entry.Values;
		}

		return new ReadOnlyDictionary<string, StringValues>(dict);
	}

	/// <summary>
	/// Removes elements from a collection based on another collection's entries. 
	/// The modified collection is returned after the operation.
	/// </summary>
	/// <param name="left">The collection from which elements will be removed.</param>
	/// <param name="right">The collection containing entries that specify which elements to remove.</param>
	/// <returns>The updated collection after specified elements have been removed.</returns>
	public static ElementCollection Subtract(ElementCollection left, ElementCollection right)
	{
		if (left.IsEmpty || right.IsEmpty)
		{
			return left.Copy();
		}

		ElementCollection result = left.Copy();
		foreach (ElementEntry entry in right)
		{
			result.Remove(entry.Key);
		}

		return result;
	}

	/// <summary>
	/// Converts a collection of entries into a read-only dictionary with string keys and StringValues.
	/// </summary>
	/// <returns>Returns a ReadOnlyDictionary containing the entries.</returns>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ReadOnlyDictionary<string, StringValues> ToReadOnlyDictionary() => this;

	/// <summary>
	/// Converts the collection to a regular Dictionary.
	/// </summary>
	/// <returns>A new Dictionary containing the entries.</returns>
	public Dictionary<string, StringValues> ToDictionary()
	{
		if (IsEmpty)
		{
			return new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
		}

		var dict = new Dictionary<string, StringValues>(Count, StringComparer.OrdinalIgnoreCase);
		foreach (ElementEntry entry in _entries)
		{
			dict[entry.Key] = entry.Values;
		}
		return dict;
	}

	/// <summary>
	/// Returns a string representation of the collection, where entries are formatted as "key=value1,value2" 
	/// and separated by semicolons.
	/// </summary>
	/// <returns>A string representation of the collection. Returns an empty string if the collection is empty.</returns>
	public override string ToString()
	{
		if (IsEmpty)
		{
			return string.Empty;
		}

		int estimatedCapacity = Count * 32;
		var builder = new StringBuilder(estimatedCapacity);
		bool first = true;

		foreach (ElementEntry entry in _entries)
		{
			if (!first)
			{
				builder.Append(Environment.NewLine);
			}

			first = false;

			builder.Append(entry.Key);
			builder.Append('=');

			if (entry.Values.Count > 0)
			{
				builder.Append(entry.Values.StringJoin(","));
			}
		}

		return builder.ToString();
	}

	/// <summary>
	/// Returns a detailed string representation useful for debugging.
	/// </summary>
	/// <returns>A detailed string representation of the collection.</returns>
	public string ToDebugString()
	{
		if (IsEmpty)
		{
			return "ElementCollection { Empty }";
		}

		int estimatedCapacity = Count * 32;
		var builder = new StringBuilder(estimatedCapacity);
		builder.Append(CultureInfo.InvariantCulture, $"ElementCollection {{ Count = {Count}, Entries = [ ");

		bool first = true;
		foreach (ElementEntry entry in _entries)
		{
			if (!first)
			{
				builder.Append(Environment.NewLine);
			}

			first = false;
			builder.Append(CultureInfo.InvariantCulture, $"{{ Key = \"{entry.Key}\", Values = [{entry.Values.StringJoin(", ")}] }}");
		}

		builder.Append(" ] }");
		return builder.ToString();
	}
}

/// <summary>
/// Provides a source generation context for serializing and deserializing ElementCollection objects using System.Text.Json.
/// </summary>
/// <remarks>This context enables efficient, compile-time generation of serialization logic for the ElementCollection
/// type and its associated ElementEntry and StringValues types. Use this context with System.Text.Json serialization APIs 
/// to improve performance and reduce runtime reflection when working with ElementCollection instances. This approach is 
/// preferred over custom JsonConverter implementations for better AOT compatibility and performance in .NET 10.</remarks>
[JsonSourceGenerationOptions(
	WriteIndented = true,
	PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
	DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	PropertyNameCaseInsensitive = true,
	UseStringEnumConverter = true)]
[JsonSerializable(typeof(ElementCollection))]
[JsonSerializable(typeof(ElementCollection[]))]
[JsonSerializable(typeof(List<ElementCollection>))]
[JsonSerializable(typeof(IEnumerable<ElementCollection>))]
[JsonSerializable(typeof(Dictionary<string, ElementCollection>))]
[JsonSerializable(typeof(ElementEntry))]
[JsonSerializable(typeof(ElementEntry[]))]
[JsonSerializable(typeof(List<ElementEntry>))]
[JsonSerializable(typeof(IEnumerable<ElementEntry>))]
[JsonSerializable(typeof(StringValues))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(ReadOnlyDictionary<string, StringValues>))]
[JsonSerializable(typeof(Dictionary<string, StringValues>))]
public partial class ElementCollectionContext : JsonSerializerContext { }
