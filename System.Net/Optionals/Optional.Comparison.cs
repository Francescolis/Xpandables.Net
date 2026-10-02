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

namespace System.Optionals;

public readonly partial record struct Optional<T> :
	IEquatable<Optional<T>>, IEquatable<T>,
	IComparable<Optional<T>>, IComparable<T>,
	IStructuralEquatable, IStructuralComparable,
	IFormattable
{
	/// <inheritdoc/>
	public readonly int CompareTo(Optional<T> other) =>
		CompareEmptiness(IsEmpty, other.IsEmpty) ?? Comparer<T>.Default.Compare(Value, other.Value);

	/// <inheritdoc/>
	public readonly int CompareTo(T? other) =>
		CompareEmptiness(IsEmpty, other is null) ?? Comparer<T>.Default.Compare(Value, other);

	/// <inheritdoc/>
	public readonly int CompareTo(object? other, IComparer comparer)
	{
		ArgumentNullException.ThrowIfNull(comparer);
		return other switch
		{
			// null is an empty optional, as for CompareTo(T?); another type sorts after this one.
			null => CompareEmptiness(IsEmpty, otherEmpty: true)!.Value,
			Optional<T> optional => CompareEmptiness(IsEmpty, optional.IsEmpty) ?? comparer.Compare(Value, optional.Value),
			T value => CompareEmptiness(IsEmpty, otherEmpty: false) ?? comparer.Compare(Value, value),
			_ => -1
		};
	}

	// Empty sorts first and two empties are equal; null when both hold a value and the values decide.
	private static int? CompareEmptiness(bool empty, bool otherEmpty) =>
		(empty, otherEmpty) switch
		{
			(true, true) => 0,
			(true, false) => -1,
			(false, true) => 1,
			_ => null,
		};

	/// <inheritdoc/>
	public readonly bool Equals(T? other) =>
		other is not null
		&& IsNotEmpty && EqualityComparer<T>.Default.Equals(Value, other);

	/// <inheritdoc/>
	public readonly bool Equals(object? other, IEqualityComparer comparer)
	{
		ArgumentNullException.ThrowIfNull(comparer);
		// Two empties are equal, as their CompareTo and record equality say.
		return other is Optional<T> optional
			&& (IsEmpty
				? optional.IsEmpty
				: optional.IsNotEmpty && comparer.Equals(Value, optional.Value));
	}

	/// <inheritdoc/>
	public readonly int GetHashCode(IEqualityComparer comparer)
	{
		ArgumentNullException.ThrowIfNull(comparer);
		HashCode hashCode = new();
		hashCode.Add(IsNotEmpty);
		if (IsNotEmpty)
		{
			hashCode.Add(comparer.GetHashCode(Value));
		}

		return hashCode.ToHashCode();
	}

	/// <summary>
	/// Returns the string representation of the value in the optional, 
	/// if not returns <see cref="string.Empty"/> .
	/// </summary>
	/// <returns>The string representation of the value.</returns>
	public override readonly string ToString()
		=> IsNotEmpty ? $"{Value}" : string.Empty;

	/// <inheritdoc/>
	public readonly string ToString(string? format, IFormatProvider? formatProvider) =>
		IsNotEmpty
			? string.Format(formatProvider, "{0:" + format + "}", Value)
			: string.Empty;
}
