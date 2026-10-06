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
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace System.Optionals;

/// <summary>
/// Represents an optional value that may or may not be present.
/// </summary>
/// <remarks>Use this type to indicate the presence or absence of a value without resorting to null references. An
/// instance can be empty or contain a value of type T. Accessing the value when it is not present will result in an
/// exception. This type is useful for APIs that need to distinguish between 'no value' and a value of T, including when
/// T is a reference type.</remarks>
/// <typeparam name="T">The type of the value that may be contained by the optional.</typeparam>
[DebuggerDisplay($"{{{nameof(GetDebuggerDisplay)}(),nq}}")]
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Named after the concept it models; Optional is a keyword in Visual Basic only, where the type is written [Optional].")]
public readonly partial record struct Optional<T> : IEnumerable<T>
{
	private readonly T? _value;
	private readonly bool _hasValue;

	[MemberNotNullWhen(true, nameof(Value), nameof(_value))]
	private readonly bool HasValue => _hasValue;

	// A null payload is "no value": HasValue guarantees a non-null Value ([MemberNotNullWhen]), so an
	// optional holding null would break that contract. Every factory path (Some, Map, Bind, Empty(Func),
	// implicit conversion, JSON) goes through this constructor.
	internal Optional(T? value)
	{
		_value = value;
		_hasValue = value is not null;
	}

	internal Optional(T? value, bool hasValue)
	{
		_value = value;
		_hasValue = hasValue;
	}

	/// <summary>
	/// Gets the value of the optional if it is present.
	/// </summary>
	/// <exception cref="InvalidOperationException">Thrown when the value is 
	/// not present.</exception>
	public readonly T Value =>
		HasValue
			? _value
			: throw new InvalidOperationException("Value is not present.");

	/// <summary>
	/// Returns the stored value if it is present; otherwise, returns the specified default value.
	/// </summary>
	/// <param name="defaultValue">The value to return if no value is currently stored.</param>
	/// <returns>The stored value if present; otherwise, the value of <paramref name="defaultValue"/>.</returns>
	public readonly T GetValueOrDefault(T defaultValue) =>
		HasValue ? _value : defaultValue;

	/// <summary>
	/// Returns the stored value if it is present; otherwise, returns a value produced by the specified default value
	/// factory.
	/// </summary>
	/// <param name="defaultValueFactory">A function that provides a default value to return if no value is present. Cannot be null.</param>
	/// <returns>The stored value if present; otherwise, the value returned by <paramref name="defaultValueFactory"/>.</returns>
	public readonly T GetValueOrDefault(Func<T> defaultValueFactory)
	{
		ArgumentNullException.ThrowIfNull(defaultValueFactory);
		return HasValue ? _value : defaultValueFactory();
	}

	/// <summary>
	/// Gets a value indicating whether the optional is empty.
	/// </summary>
	[MemberNotNullWhen(false, nameof(Value), nameof(_value))]
	public readonly bool IsEmpty => !HasValue;

	/// <summary>
	/// Gets a value indicating whether the optional is not empty.
	/// </summary>
	[MemberNotNullWhen(true, nameof(Value), nameof(_value))]
	public readonly bool IsNotEmpty => HasValue;

	/// <summary>Enumerates the value, when there is one, without allocating.</summary>
	public readonly Enumerator GetEnumerator() => new(this);

	readonly IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

	readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	/// <summary>Enumerates the value of an <see cref="Optional{T}"/>: once when there is one, never otherwise.</summary>
	public struct Enumerator : IEnumerator<T>
	{
		private readonly Optional<T> _optional;
		private bool _moved;

		internal Enumerator(Optional<T> optional)
		{
			_optional = optional;
			_moved = false;
		}

		/// <inheritdoc/>
		public readonly T Current => _optional._value!;

		readonly object? IEnumerator.Current => Current;

		/// <inheritdoc/>
		public bool MoveNext()
		{
			bool first = !_moved && _optional._hasValue;
			_moved = true;
			return first;
		}

		/// <inheritdoc/>
		public void Reset() => _moved = false;

		/// <inheritdoc/>
		public readonly void Dispose() { }
	}

	private string GetDebuggerDisplay()
	{
		if (IsEmpty)
		{
			return "Empty";
		}

		return Value?.ToString() ?? string.Empty;
	}
}
