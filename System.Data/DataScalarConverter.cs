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

using System.Globalization;

namespace System.Data;

/// <summary>
/// Converts a value read from a <see cref="Common.DbDataReader"/> to a scalar CLR type without reflection.
/// </summary>
/// <remarks>
/// <para>Scalar mapping used to call <c>ChangeTypeNullable(value, resultType, culture)</c>, a general-purpose
/// conversion engine that reaches <c>MakeGenericType</c>, <c>Activator.CreateInstance</c>,
/// <c>TypeDescriptor.GetConverter</c> and reflection-based <c>JsonSerializer</c> in order to handle collections,
/// dictionaries and dynamic objects. None of that is reachable for a scalar, and none of it survives trimming or
/// AOT compilation — yet the call sites suppressed IL2026/IL3050/IL2072 unconditionally with
/// <c>Justification = "&lt;Pending&gt;"</c>, so a published application failed at run time rather than at build
/// time.</para>
/// <para>Everything below is AOT-safe. <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/> carries no
/// trimming or dynamic-code requirement of its own: it dispatches through <see cref="IConvertible"/>, which every
/// primitive already implements. The remaining arms cover the types ADO.NET providers return in shapes
/// <see cref="IConvertible"/> does not bridge — most commonly a <see cref="Guid"/> surfacing as a string or a
/// byte array, which is what SQLite and MySQL do.</para>
/// <para>Conversion is always <see cref="CultureInfo.InvariantCulture"/>. A database value has no culture, and
/// parsing one under the server's ambient culture makes the same row read differently on a <c>de-DE</c> host.</para>
/// </remarks>
internal static class DataScalarConverter
{
	/// <summary>
	/// Converts <paramref name="value"/> to <typeparamref name="TResult"/>.
	/// </summary>
	/// <typeparam name="TResult">The scalar type to produce.</typeparam>
	/// <param name="value">The raw provider value. <see cref="DBNull"/> and <see langword="null"/> yield the default.</param>
	/// <returns>The converted value, or the default of <typeparamref name="TResult"/> for a null database value.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted to <typeparamref name="TResult"/>.</exception>
	internal static TResult Convert<TResult>(object? value)
	{
		if (value is null || value == DBNull.Value)
		{
			return default!;
		}

		// Providers usually hand back exactly the requested type; take that before doing any work.
		if (value is TResult typed)
		{
			return typed;
		}

		Type target = Nullable.GetUnderlyingType(typeof(TResult)) ?? typeof(TResult);

		return (TResult)ConvertToType(value, target);
	}

	/// <summary>
	/// Converts <paramref name="value"/> to <paramref name="targetType"/>, for call sites where the target is only
	/// known as a <see cref="Type"/> — a constructor parameter or a property being populated during materialisation.
	/// </summary>
	/// <param name="value">The raw provider value.</param>
	/// <param name="targetType">The type to convert to.</param>
	/// <returns>The converted value, or <see langword="null"/> for a null database value.</returns>
	/// <exception cref="InvalidCastException">The value cannot be converted to <paramref name="targetType"/>.</exception>
	internal static object? Convert(object? value, Type targetType)
	{
		ArgumentNullException.ThrowIfNull(targetType);

		if (value is null || value == DBNull.Value)
		{
			return null;
		}

		Type target = Nullable.GetUnderlyingType(targetType) ?? targetType;

		return target.IsInstanceOfType(value) ? value : ConvertToType(value, target);
	}

	private static object ConvertToType(object value, Type target)
	{
		if (target.IsEnum)
		{
			// A provider stores an enum as its numeric column type, but a text column round-trips as a name.
			return value is string name
				? Enum.Parse(target, name, ignoreCase: true)
				: Enum.ToObject(target, value);
		}

		if (target == typeof(Guid))
		{
			return value switch
			{
				string text => Guid.Parse(text, CultureInfo.InvariantCulture),
				byte[] bytes => new Guid(bytes),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(DateTimeOffset))
		{
			return value switch
			{
				// A DateTime with DateTimeKind.Unspecified is what most providers hand back, and
				// new DateTimeOffset(dateTime) binds that to the *server's* local offset. The same row
				// would then read differently on two machines in different time zones — the same class of
				// bug as parsing a value under the ambient culture. A database column carries no zone, so
				// an unspecified kind is taken as UTC.
				DateTime { Kind: DateTimeKind.Unspecified } naive =>
					new DateTimeOffset(DateTime.SpecifyKind(naive, DateTimeKind.Utc)),
				DateTime dateTime => new DateTimeOffset(dateTime),
				string text => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(TimeSpan))
		{
			return value switch
			{
				string text => TimeSpan.Parse(text, CultureInfo.InvariantCulture),
				long ticks => new TimeSpan(ticks),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(DateOnly))
		{
			return value switch
			{
				DateTime dateTime => DateOnly.FromDateTime(dateTime),
				string text => DateOnly.Parse(text, CultureInfo.InvariantCulture),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(TimeOnly))
		{
			return value switch
			{
				DateTime dateTime => TimeOnly.FromDateTime(dateTime),
				TimeSpan timeSpan => TimeOnly.FromTimeSpan(timeSpan),
				string text => TimeOnly.Parse(text, CultureInfo.InvariantCulture),
				_ => throw Incompatible(value, target)
			};
		}

		if (target == typeof(byte[]))
		{
			return value is byte[] bytes ? bytes : throw Incompatible(value, target);
		}

		// Covers every primitive plus string, decimal and DateTime, including the widening a provider
		// forces — SQLite returning Int64 for an Int32 column being the common case. The TypeCode guard
		// keeps composite targets out: Convert.ChangeType would reach them only to throw, with a message
		// that says nothing about what the caller should do instead.
		if (value is IConvertible && Type.GetTypeCode(target) != TypeCode.Object)
		{
			return System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
		}

		// A wrapper — a strongly-typed identifier — is read back through its conversion from the scalar it is
		// written as. Parameters were unwrapped on the way in, so such a column could be written but not read.
		if (WrapperConversions.GetOrAdd(target, FindWrapperConversion) is { } conversion)
		{
			object inner = conversion.Source.IsInstanceOfType(value) ? value : ConvertToType(value, conversion.Source);
			return conversion.Convert(inner);
		}

		throw Incompatible(value, target);
	}

	private sealed record WrapperConversion(Type Source, Func<object, object> Convert);

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, WrapperConversion?> WrapperConversions = new();

	/// <summary>
	/// Finds the public static conversion (<c>op_Implicit</c>, else <c>op_Explicit</c>) from a scalar to
	/// <paramref name="target"/>.
	/// </summary>
	[Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070:DynamicallyAccessedMembers on Type.GetMethods",
		Justification = "The target is the declared type of a mapped property; if the trimmer removed its conversion, the value is reported as incompatible.")]
	private static WrapperConversion? FindWrapperConversion(Type target)
	{
		WrapperConversion? explicitConversion = null;

		foreach (System.Reflection.MethodInfo method in target.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
		{
			if (method.ReturnType != target
				|| method.GetParameters() is not [{ ParameterType: var source }]
				|| source == target
				|| Type.GetTypeCode(Nullable.GetUnderlyingType(source) ?? source) == TypeCode.Object
					&& source != typeof(Guid) && source != typeof(byte[]) && source != typeof(DateTimeOffset)
					&& source != typeof(TimeSpan) && source != typeof(DateOnly) && source != typeof(TimeOnly))
			{
				continue;
			}

			if (method.Name == "op_Implicit")
			{
				return new WrapperConversion(Nullable.GetUnderlyingType(source) ?? source, SqlParameterBinder.CompileConversion(method));
			}

			if (method.Name == "op_Explicit")
			{
				explicitConversion ??= new WrapperConversion(Nullable.GetUnderlyingType(source) ?? source, SqlParameterBinder.CompileConversion(method));
			}
		}

		return explicitConversion;
	}

	private static InvalidCastException Incompatible(object value, Type target) =>
		new($"Cannot convert a database value of type '{value.GetType()}' to '{target}'. Only scalar " +
			"conversions are supported. A column that holds a serialized collection or object must be " +
			"mapped to a string property and deserialized explicitly — the previous behaviour of splitting " +
			"text on commas, or deserializing any value that merely started with '{' or '[', silently " +
			"corrupted ordinary text columns.");
}
