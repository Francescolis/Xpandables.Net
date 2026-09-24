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
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Optional is the public name of the type since its first release; it collides only with a Visual Basic keyword, which VB callers escape as [Optional].")]
public readonly partial record struct Optional<T> : IEnumerable<T>
{
	private readonly T? _value;
	private readonly bool _hasValue;

	[MemberNotNullWhen(true, nameof(Value), nameof(_value))]
	private readonly bool HasValue => _hasValue;

	internal Optional(T? value)
	{
		_value = value;
		_hasValue = true;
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
		_value is T value
			? value
			: throw new InvalidOperationException("Value is not present.");

	/// <summary>
	/// Returns the stored value if it is present; otherwise, returns the specified default value.
	/// </summary>
	/// <param name="defaultValue">The value to return if no value is currently stored.</param>
	/// <returns>The stored value if present; otherwise, the value of <paramref name="defaultValue"/>.</returns>
	public readonly T GetValueOrDefault(T defaultValue) =>
		_value is T value ? value : defaultValue;

	/// <summary>
	/// Returns the stored value if it is present; otherwise, returns a value produced by the specified default value
	/// factory.
	/// </summary>
	/// <param name="defaultValueFactory">A function that provides a default value to return if no value is present. Cannot be null.</param>
	/// <returns>The stored value if present; otherwise, the value returned by <paramref name="defaultValueFactory"/>.</returns>
	public readonly T GetValueOrDefault(Func<T> defaultValueFactory)
	{
		ArgumentNullException.ThrowIfNull(defaultValueFactory);
		return _value is T value ? value : defaultValueFactory();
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

	/// <inheritdoc/>
	public readonly IEnumerator<T> GetEnumerator() =>
		HasValue
			? new List<T> { Value }.GetEnumerator()
			: Enumerable.Empty<T>().GetEnumerator();

	readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	private string GetDebuggerDisplay()
	{
		if (IsEmpty)
		{
			return "Empty";
		}

		return Value?.ToString() ?? string.Empty;
	}
}
