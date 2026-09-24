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

using System.Collections;
using System.Collections.Immutable;

namespace System.Generators;

/// <summary>
/// An immutable array compared by its elements, for the models an incremental generator caches.
/// </summary>
/// <remarks>
/// <see cref="ImmutableArray{T}"/> compares by reference: a model holding one is never equal to the model the
/// previous run produced, so every step after it re-runs on every keystroke. Models hold this type instead,
/// and only elements that are themselves value-equatable (strings, numbers, records of them).
/// </remarks>
/// <typeparam name="T">The element type.</typeparam>
internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IReadOnlyList<T>
	where T : IEquatable<T>
{
	private readonly T[]? _items;

	/// <summary>Wraps <paramref name="items"/>; the array must not be modified afterwards.</summary>
	public EquatableArray(T[] items) => _items = items;

	/// <summary>An empty array.</summary>
	public static EquatableArray<T> Empty => new([]);

	/// <inheritdoc/>
	public int Count => _items?.Length ?? 0;

	/// <inheritdoc/>
	public T this[int index] => _items![index];

	/// <inheritdoc/>
	public bool Equals(EquatableArray<T> other)
	{
		T[] left = _items ?? [];
		T[] right = other._items ?? [];

		if (left.Length != right.Length)
		{
			return false;
		}

		for (int i = 0; i < left.Length; i++)
		{
			if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
			{
				return false;
			}
		}

		return true;
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

	/// <inheritdoc/>
	public override int GetHashCode()
	{
		unchecked
		{
			int hash = 17;
			foreach (T item in _items ?? [])
			{
				hash = (hash * 31) + (item is null ? 0 : EqualityComparer<T>.Default.GetHashCode(item));
			}

			return hash;
		}
	}

	/// <inheritdoc/>
	public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(_items ?? [])).GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	/// <summary>Compares two arrays by their elements.</summary>
	public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

	/// <summary>Compares two arrays by their elements.</summary>
	public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);
}

/// <summary>
/// Creates <see cref="EquatableArray{T}"/> values.
/// </summary>
internal static class EquatableArray
{
	/// <summary>Copies <paramref name="items"/> into an equatable array.</summary>
	public static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T> items)
		where T : IEquatable<T> => new([.. items]);
}
