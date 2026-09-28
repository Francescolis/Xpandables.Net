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
using System.Collections.Immutable;

namespace System.Generators;

/// <summary>An immutable array compared by content, so that the model records compare by value.</summary>
internal readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>
	where T : IEquatable<T>
{
	private readonly ImmutableArray<T> _items = items.IsDefault ? [] : items;

	/// <summary>Never default, even for <c>default(EquatableArray&lt;T&gt;)</c>.</summary>
	public ImmutableArray<T> Items => _items.IsDefault ? [] : _items;

	public int Length => Items.Length;

	public T this[int index] => Items[index];

	public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

	public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);

	public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

	public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

	public override int GetHashCode()
	{
		int hash = 17;
		foreach (T item in Items)
		{
			hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
		}

		return hash;
	}

	public ImmutableArray<T>.Enumerator GetEnumerator() => Items.GetEnumerator();
}

/// <summary>Builds <see cref="EquatableArray{T}"/> values.</summary>
internal static class EquatableArray
{
	public static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T> items)
		where T : IEquatable<T> =>
		new([.. items]);
}
