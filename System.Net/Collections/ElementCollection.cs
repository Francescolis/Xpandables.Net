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
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Primitives;

namespace System.Collections;

/// <summary>
/// Represents a thread-safe, insertion-ordered collection of <see cref="ElementEntry"/> objects with case-insensitive
/// keys, allowing addition, removal and merging of entries.
/// </summary>
/// <remarks>
/// <para>Writes and key lookups take an internal lock; the count and the enumeration read an immutable snapshot of the
/// entries, published under the lock and replaced by the next write, so enumerating while other threads write never
/// throws and repeated reads do not copy the entries again.</para>
/// <para><see cref="Add(ElementEntry)"/> merges the values of an entry whose key is already present (compared with
/// <see cref="StringComparer.OrdinalIgnoreCase"/>) instead of adding a second entry.</para>
/// <para>Equality is content-based and ignores entry order; the hash code combines the case-insensitive keys. The
/// collection is mutable: do not use it as a dictionary key or a set element, since its hash code changes with its
/// keys.</para>
/// </remarks>
[JsonConverter(typeof(ElementCollectionJsonConverterFactory))]
public sealed class ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>
{
	// The entries, in insertion order; also the lock of every read and write (private: nothing else locks on it).
	private readonly List<ElementEntry> _entries;

	// OrdinalIgnoreCase, not Ordinal: the collection's primary cargo is HTTP header entries,
	// whose names are case-insensitive by RFC 9110. The distinction is invisible against
	// Kestrel, which echoes the casing the server wrote - and fatal behind any Go-based
	// reverse proxy (Caddy, Traefik), which canonicalises "ReturnToken" to "Returntoken" on
	// HTTP/1.1 and to "returntoken" on HTTP/2. An Ordinal index would make every such lookup
	// miss, so a client behind the proxy would read null headers from responses that carry them.
	// Add() merges through this comparison, so a collection can never hold two keys differing
	// only in case - which keeps ToDictionary conversions collision-free.
	// Built past IndexThreshold entries: below it, comparing the keys is faster than hashing them, and costs no dictionary.
	private Dictionary<string, int>? _index;
	private const int IndexThreshold = 8;

	// Invalidated by every write; rebuilt by the next read that needs it. Read without the lock once published: it is never
	// changed, a write replaces it.
	private volatile ElementEntry[]? _snapshot;

	/// <summary>
	/// Initializes a new, empty instance of the <see cref="ElementCollection"/> class.
	/// </summary>
	public ElementCollection() : this(0)
	{
	}

	private ElementCollection(int capacity)
	{
		_entries = new List<ElementEntry>(capacity);
		_index = capacity > IndexThreshold ? new Dictionary<string, int>(capacity, StringComparer.OrdinalIgnoreCase) : null;
	}

	internal ElementCollection(ElementEntry entry) : this(1)
	{
		Add(entry);
	}

	internal ElementCollection(string key, params string[] values)
		: this(new ElementEntry(key, values))
	{
	}

	internal ElementCollection(IEnumerable<ElementEntry> entries) : this(entries.TryGetNonEnumeratedCount(out int count) ? count : 0)
	{
		foreach (ElementEntry entry in entries)
		{
			ArgumentNullException.ThrowIfNull(entry);
			ArgumentException.ThrowIfNullOrEmpty(entry.Key);

			// Not published yet: no other thread can observe it, so its lock is not needed.
			AddCore(entry);
		}
	}

	/// <summary>
	/// Gets the number of entries in the collection.
	/// </summary>
	public int Count
	{
		get
		{
			if (_snapshot is { } snapshot)
			{
				return snapshot.Length;
			}

			lock (_entries)
			{
				return _entries.Count;
			}
		}
	}

	/// <summary>
	/// Gets a value indicating whether this collection is empty.
	/// </summary>
	public bool IsEmpty => Count == 0;

	/// <summary>
	/// Gets all keys in the collection, in insertion order.
	/// </summary>
	public IEnumerable<string> Keys => Snapshot().Select(static entry => entry.Key);

	/// <summary>
	/// Gets all values in the collection, in insertion order.
	/// </summary>
	public IEnumerable<StringValues> Values => Snapshot().Select(static entry => entry.Values);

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
	/// Creates a new <see cref="ElementCollection"/> with the specified entries, merging duplicate keys.
	/// </summary>
	/// <param name="entries">The entries to add.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entries.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="entries"/> is <see langword="null"/>.</exception>
	public static ElementCollection With(IEnumerable<ElementEntry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);
		return new(entries);
	}

	/// <summary>
	/// Creates a new <see cref="ElementCollection"/> from a dictionary of key-value pairs.
	/// </summary>
	/// <remarks>Entries go through <see cref="Add(ElementEntry)"/>: keys differing only in case are merged, and a null
	/// or empty key throws.</remarks>
	/// <param name="dictionary">The dictionary to convert to an ElementCollection.</param>
	/// <returns>A new <see cref="ElementCollection"/> containing the dictionary entries.</returns>
	public static ElementCollection FromDictionary(IReadOnlyDictionary<string, StringValues> dictionary)
	{
		ArgumentNullException.ThrowIfNull(dictionary);

		ElementCollection collection = new(dictionary.Count);
		foreach (KeyValuePair<string, StringValues> pair in dictionary)
		{
			collection.Add(new ElementEntry(pair.Key, pair.Value));
		}

		return collection;
	}

	/// <summary>
	/// Gets the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element to get.</param>
	/// <returns>The <see cref="ElementEntry"/> associated with the specified key, or <c>null</c> if the key is not found.</returns>
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
	public ElementEntry? this[string key] => TryGetEntry(key, out ElementEntry? entry) ? entry : null;

	/// <summary>
	/// Tries to get the <see cref="ElementEntry"/> associated with the specified key.
	/// </summary>
	/// <param name="key">The key to locate.</param>
	/// <param name="entry">When this method returns, contains the entry associated with the specified key, if the key is found; otherwise, <see langword="null"/>.</param>
	/// <returns><c>true</c> if the collection contains an entry with the specified key; otherwise, <c>false</c>.</returns>
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
	public bool TryGetEntry(string key, [NotNullWhen(true)] out ElementEntry? entry)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		lock (_entries)
		{
			int index = IndexOf(key);
			if (index >= 0)
			{
				entry = _entries[index];
				return true;
			}
		}

		entry = null;
		return false;
	}

	/// <summary>
	/// Attempts to get the element entry associated with the specified key.
	/// </summary>
	/// <param name="key">The key of the element entry to get.</param>
	/// <returns>The element entry if found; otherwise, <see langword="null"/>.</returns>
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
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

		StringValues values = TryGetStringValues(key);
		if (values.Count > 0)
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

		StringValues values = TryGetStringValues(key);
		if (values.Count > 0)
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
	/// <exception cref="ArgumentException">Thrown when key is null or empty.</exception>
	public bool ContainsKey(string key)
	{
		ArgumentException.ThrowIfNullOrEmpty(key);
		lock (_entries)
		{
			return IndexOf(key) >= 0;
		}
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection.
	/// If an entry with the same key (compared case-insensitively) already exists, the new values are appended to the
	/// existing ones, unless they are identical to the existing values (the same values in the same order).
	/// </summary>
	/// <param name="entry">The <see cref="ElementEntry"/> to add.</param>
	/// <exception cref="ArgumentException">Thrown when the entry key is null or empty.</exception>
	public void Add(ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentException.ThrowIfNullOrEmpty(entry.Key);

		lock (_entries)
		{
			AddCore(entry);
		}
	}

	/// <summary>
	/// Adds an <see cref="ElementEntry"/> to the collection with the specified key and values.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="key">The key of the element to add.</param>
	/// <param name="values">The values of the element to add.</param>
	public void Add(string key, params string[] values) => Add(new ElementEntry(key, values));

	/// <summary>
	/// Adds a single value to an existing key or creates a new entry if the key doesn't exist.
	/// </summary>
	/// <param name="key">The key of the element.</param>
	/// <param name="value">The single value to add.</param>
	public void Add(string key, string value) => Add(new ElementEntry(key, value));

	/// <summary>
	/// Adds a range of key-value pairs to the collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new values.
	/// </summary>
	/// <param name="values">The dictionary of key-value pairs to add.</param>
	public void AddRange(IReadOnlyDictionary<string, string> values)
	{
		ArgumentNullException.ThrowIfNull(values);

		foreach (KeyValuePair<string, string> pair in values)
		{
			Add(pair.Key, pair.Value);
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

		foreach (KeyValuePair<string, StringValues> pair in values)
		{
			Add(new ElementEntry(pair.Key, pair.Value));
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

		lock (_entries)
		{
			int index = IndexOf(key);
			if (index < 0)
			{
				return false;
			}

			RemoveAtCore(index);
			return true;
		}
	}

	/// <summary>
	/// Merges the specified <see cref="ElementCollection"/> into the current collection.
	/// If an entry with the same key already exists, it merges the values of the existing entry with the new entry.
	/// </summary>
	/// <remarks>The source is read from a snapshot taken before this instance is locked, so two collections merged
	/// into each other concurrently cannot deadlock.</remarks>
	/// <param name="collection">The <see cref="ElementCollection"/> to merge with the current collection.</param>
	/// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
	public void Merge(ElementCollection collection)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementEntry[] entries = collection.Snapshot();

		lock (_entries)
		{
			foreach (ElementEntry entry in entries)
			{
				AddCore(entry);
			}
		}
	}

	/// <summary>Merges the entries of <paramref name="source"/> under one lock, a key already present handled by
	/// <paramref name="strategy"/>: concatenated, kept, replaced (moved last), or refused.</summary>
	/// <exception cref="InvalidOperationException"><paramref name="strategy"/> is <see cref="Results.MergeStrategy.Throw"/>
	/// and a key is present.</exception>
	internal void MergeFrom(ElementCollection source, Results.MergeStrategy strategy)
	{
		ElementEntry[] entries = source.Snapshot();

		lock (_entries)
		{
			foreach (ElementEntry entry in entries)
			{
				int index = IndexOf(entry.Key);
				if (index < 0 || strategy is Results.MergeStrategy.Concat)
				{
					AddCore(entry);
				}
				else if (strategy is Results.MergeStrategy.Throw)
				{
					throw new InvalidOperationException(
						$"Duplicate key '{entry.Key}' encountered during merge with MergeStrategy.Throw.");
				}
				else if (strategy is Results.MergeStrategy.Replace)
				{
					RemoveAtCore(index);
					AddCore(entry);
				}
				else if (strategy is not Results.MergeStrategy.KeepExisting)
				{
					// Any other value concatenates, as the default strategy does.
					AddCore(entry);
				}
			}
		}
	}

	/// <summary>
	/// Clears all the entries from the collection.
	/// </summary>
	public void Clear()
	{
		lock (_entries)
		{
			_entries.Clear();
			_index = null;
			_snapshot = null;
		}
	}

	/// <summary>
	/// Creates a shallow copy of the current collection.
	/// </summary>
	/// <returns>A new <see cref="ElementCollection"/>, never shared, that is a copy of the current collection.</returns>
	public ElementCollection Copy()
	{
		ElementEntry[] entries = Snapshot();

		ElementCollection copy = new(entries.Length);
		foreach (ElementEntry entry in entries)
		{
			// The copy is not published yet: no other thread can observe it, so its lock is not needed.
			copy.AddCore(entry);
		}

		return copy;
	}

	/// <summary>Enumerates the entries as they are when the enumeration starts, without allocating: later writes do not
	/// change it.</summary>
	public Enumerator GetEnumerator() => new(Snapshot());

	IEnumerator<ElementEntry> IEnumerable<ElementEntry>.GetEnumerator() => GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	/// <summary>Enumerates the entries of an <see cref="ElementCollection"/> as they were when the enumeration started.</summary>
	public struct Enumerator : IEnumerator<ElementEntry>
	{
		private readonly ElementEntry[] _entries;
		private int _index;

		internal Enumerator(ElementEntry[] entries)
		{
			_entries = entries;
			_index = -1;
		}

		/// <inheritdoc/>
		public readonly ElementEntry Current => _entries[_index];

		readonly object IEnumerator.Current => Current;

		/// <inheritdoc/>
		public bool MoveNext() => _entries is not null && ++_index < _entries.Length;

		/// <inheritdoc/>
		public void Reset() => _index = -1;

		/// <inheritdoc/>
		public readonly void Dispose() { }
	}

	/// <summary>
	/// Determines whether the specified collection holds the same entries as the current collection, in any order.
	/// Keys are compared case-insensitively, values ordinally and in order.
	/// </summary>
	/// <param name="other">The collection to compare with.</param>
	/// <returns><see langword="true"/> if both collections hold the same entries; otherwise, <see langword="false"/>.</returns>
	public bool Equals(ElementCollection? other)
	{
		if (other is null)
		{
			return false;
		}

		if (ReferenceEquals(this, other))
		{
			return true;
		}

		ElementEntry[] entries = Snapshot();
		ElementEntry[] otherEntries = other.Snapshot();

		if (entries.Length != otherEntries.Length)
		{
			return false;
		}

		if (entries.Length == 0)
		{
			return true;
		}

		// Each entry found through the other collection's lookup (its lock taken alone: the two collections' locks are
		// never held at the same time); values compared as values, in order.
		foreach (ElementEntry entry in entries)
		{
			if (!other.TryGetEntry(entry.Key, out ElementEntry? otherEntry) || !StringValues.Equals(entry.Values, otherEntry.Values))
			{
				return false;
			}
		}

		return true;
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is ElementCollection other && Equals(other);

	/// <summary>
	/// Returns a hash code combining the case-insensitive keys, independent of entry order.
	/// </summary>
	/// <returns>The hash code of this collection.</returns>
	public override int GetHashCode()
	{
		int hash = 0;
		foreach (ElementEntry entry in Snapshot())
		{
			hash ^= StringComparer.OrdinalIgnoreCase.GetHashCode(entry.Key);
		}

		return hash;
	}

	/// <summary>
	/// Determines whether two collections hold the same entries.
	/// </summary>
	/// <param name="left">The first collection.</param>
	/// <param name="right">The second collection.</param>
	/// <returns><see langword="true"/> if both are <see langword="null"/> or hold the same entries.</returns>
	public static bool operator ==(ElementCollection? left, ElementCollection? right) =>
		left is null ? right is null : left.Equals(right);

	/// <summary>
	/// Determines whether two collections hold different entries.
	/// </summary>
	/// <param name="left">The first collection.</param>
	/// <param name="right">The second collection.</param>
	/// <returns><see langword="true"/> if the collections are not equal.</returns>
	public static bool operator !=(ElementCollection? left, ElementCollection? right) => !(left == right);

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> holding the entries of <paramref name="collection"/> plus
	/// <paramref name="entry"/>. The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="entry">The entry to add to the result.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry added.</returns>
	public static ElementCollection operator +(ElementCollection collection, ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementCollection result = collection.Copy();
		result.Add(entry);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> merging both collections. The operands are not modified.
	/// </summary>
	/// <param name="left">The first collection to merge.</param>
	/// <param name="right">The second collection to merge.</param>
	/// <returns>A new <see cref="ElementCollection"/> that contains the entries from both collections.</returns>
	public static ElementCollection operator +(ElementCollection left, ElementCollection right)
	{
		ArgumentNullException.ThrowIfNull(left);
		ArgumentNullException.ThrowIfNull(right);

		ElementCollection result = left.Copy();
		result.Merge(right);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the entry of the specified key. The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="key">The key of the entry to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, string key)
	{
		ArgumentNullException.ThrowIfNull(collection);

		ElementCollection result = collection.Copy();
		result.Remove(key);
		return result;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the entry whose key matches <paramref name="entry"/>.
	/// The operand is not modified.
	/// </summary>
	/// <param name="collection">The source collection.</param>
	/// <param name="entry">The entry whose key is removed.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entry removed.</returns>
	public static ElementCollection operator -(ElementCollection collection, ElementEntry entry)
	{
		ArgumentNullException.ThrowIfNull(collection);
		ArgumentNullException.ThrowIfNull(entry);

		return collection - entry.Key;
	}

	/// <summary>
	/// Returns a new <see cref="ElementCollection"/> without the keys present in <paramref name="right"/>.
	/// The operands are not modified.
	/// </summary>
	/// <param name="left">The source collection.</param>
	/// <param name="right">The collection containing the keys to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/> with the specified entries removed.</returns>
	public static ElementCollection operator -(ElementCollection left, ElementCollection right) =>
		Subtract(left, right);

	/// <summary>
	/// Returns a new collection holding the entries of <paramref name="left"/> whose keys are not present in
	/// <paramref name="right"/>. The operands are not modified.
	/// </summary>
	/// <param name="left">The source collection.</param>
	/// <param name="right">The collection containing the keys to remove.</param>
	/// <returns>A new <see cref="ElementCollection"/>.</returns>
	public static ElementCollection Subtract(ElementCollection left, ElementCollection right)
	{
		ArgumentNullException.ThrowIfNull(left);
		ArgumentNullException.ThrowIfNull(right);

		ElementCollection result = left.Copy();
		foreach (ElementEntry entry in right.Snapshot())
		{
			result.Remove(entry.Key);
		}

		return result;
	}

	/// <summary>
	/// Converts the collection into a read-only dictionary with string keys and StringValues.
	/// </summary>
	/// <returns>Returns a new ReadOnlyDictionary containing the entries.</returns>
	public ReadOnlyDictionary<string, StringValues> ToReadOnlyDictionary() => new(ToDictionary());

	/// <summary>
	/// Converts the collection to a regular Dictionary.
	/// </summary>
	/// <returns>A new Dictionary containing the entries.</returns>
	public Dictionary<string, StringValues> ToDictionary()
	{
		ElementEntry[] entries = Snapshot();

		var dictionary = new Dictionary<string, StringValues>(entries.Length, StringComparer.Ordinal);
		foreach (ElementEntry entry in entries)
		{
			dictionary[entry.Key] = entry.Values;
		}

		return dictionary;
	}

	/// <summary>
	/// Returns a string representation of the collection, where entries are formatted as "key=value1,value2"
	/// and separated by new lines.
	/// </summary>
	/// <returns>A string representation of the collection. Returns an empty string if the collection is empty.</returns>
	public override string ToString()
	{
		ElementEntry[] entries = Snapshot();
		if (entries.Length == 0)
		{
			return string.Empty;
		}

		var builder = new StringBuilder(entries.Length * 32);
		bool first = true;

		foreach (ElementEntry entry in entries)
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
				builder.Append(entry.Values.ToString());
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
		ElementEntry[] entries = Snapshot();
		if (entries.Length == 0)
		{
			return "ElementCollection { Empty }";
		}

		var builder = new StringBuilder(entries.Length * 32);
		builder.Append(CultureInfo.InvariantCulture, $"ElementCollection {{ Count = {entries.Length}, Entries = [ ");

		bool first = true;
		foreach (ElementEntry entry in entries)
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

	private ElementEntry[] Snapshot()
	{
		if (_snapshot is { } snapshot)
		{
			return snapshot;
		}

		lock (_entries)
		{
			return _snapshot ??= [.. _entries];
		}
	}

	/// <summary>An empty collection sized for <paramref name="capacity"/> entries.</summary>
	internal static ElementCollection WithCapacity(int capacity) => new(capacity);

	/// <summary>Adds <paramref name="entry"/> to a collection its caller has just created and not yet handed out: no other
	/// thread can observe it, so the lock is not needed.</summary>
	internal void AddWhileOwned(ElementEntry entry) => AddCore(entry);

	// Caller holds the lock, or owns the instance exclusively (Copy): the index of key, or -1.
	private int IndexOf(string key)
	{
		if (_index is not null)
		{
			return _index.TryGetValue(key, out int index) ? index : -1;
		}

		for (int index = 0; index < _entries.Count; index++)
		{
			if (string.Equals(_entries[index].Key, key, StringComparison.OrdinalIgnoreCase))
			{
				return index;
			}
		}

		return -1;
	}

	// Caller holds the lock, or owns the instance exclusively (Copy).
	private void AddCore(ElementEntry entry)
	{
		int existingIndex = IndexOf(entry.Key);
		if (existingIndex >= 0)
		{
			ElementEntry existing = _entries[existingIndex];

			// Merge only if the new values are not already present in the existing entry, to avoid duplicates.
			if (entry.Values.Count > 0 && !StringValues.Equals(existing.Values, entry.Values))
			{
				_entries[existingIndex] = existing with { Values = StringValues.Concat(existing.Values, entry.Values) };
				_snapshot = null;
			}

			return;
		}

		_entries.Add(entry);
		if (_index is not null)
		{
			_index[entry.Key] = _entries.Count - 1;
		}
		else if (_entries.Count > IndexThreshold)
		{
			_index = new Dictionary<string, int>(_entries.Count * 2, StringComparer.OrdinalIgnoreCase);
			for (int index = 0; index < _entries.Count; index++)
			{
				_index[_entries[index].Key] = index;
			}
		}

		_snapshot = null;
	}

	// Caller holds the lock.
	private void RemoveAtCore(int index)
	{
		if (_index is not null)
		{
			_ = _index.Remove(_entries[index].Key);
			for (int following = index + 1; following < _entries.Count; following++)
			{
				_index[_entries[following].Key] = following - 1;
			}
		}

		_entries.RemoveAt(index);
		_snapshot = null;
	}
}

/// <summary>
/// Provides a source generation context for serializing and deserializing ElementCollection objects using System.Text.Json.
/// </summary>
/// <remarks>This context generates, at compile time, the metadata of the ElementCollection type, its associated
/// ElementEntry and StringValues types, and their array, list and dictionary variants. The metadata of
/// <see cref="ElementCollection"/> and <see cref="ElementEntry"/> uses their own converters
/// (<see cref="ElementCollectionJsonConverter"/> and <see cref="ElementEntryJsonConverter"/>, declared on the types with
/// <see cref="JsonConverterAttribute"/>). The context writes compact, camel-cased JSON, omits <see langword="null"/>
/// values, reads property names case-insensitively and writes enums as strings.</remarks>
[JsonSourceGenerationOptions(
	WriteIndented = false,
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
