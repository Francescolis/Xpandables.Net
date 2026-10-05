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
using System.Linq.Expressions;
using System.Reflection;

namespace System.Data;

/// <summary>
/// Marker for the argument holders handed to a compiled-query factory. A property read off one of
/// these types inside a query expression is translated to a SQL parameter placeholder rather than
/// evaluated, so the value can be supplied at execution time.
/// </summary>
/// <remarks>
/// <para>
/// Name the arguments after what they are by marking a <c>partial</c> type <c>[DataQueryArgs]</c>;
/// the <c>Xpandables.Generators</c> package emits everything else — this interface, a
/// <see cref="ReadSlots"/> listing the properties, and a placeholder factory that calls the real
/// constructor with the paging markers in place:
/// </para>
/// <code>
/// [DataQueryArgs]
/// public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize);
///
/// DataQuery.Compile&lt;Product, ProductFilter, ProductDto&gt;(args =&gt;
///     DataQuery.For&lt;Product&gt;()
///         .Where(p =&gt; p.Price &gt; args.MinPrice &amp;&amp; p.CategoryId == args.CategoryId)
///         .Page(args.PageIndex, args.PageSize)
///         .Select(p =&gt; new ProductDto(p.Id, p.Name)));
/// </code>
/// <para>
/// Nothing about the type is discovered at run time: the slot order, the placeholder and the reader
/// all come from the generated code, or from an explicit
/// <see cref="DataQueryArgs.Register{TArgs}(Func{TArgs}, string[])"/> call for a type written by hand.
/// A type that is neither is rejected by <c>DataQuery.Compile</c>.
/// </para>
/// </remarks>
public interface IDataQueryArgs
{
	/// <summary>
	/// Returns the slot values, one per registered slot, in slot order — the public properties in
	/// declaration order for a generated type.
	/// </summary>
	object?[] ReadSlots();
}

/// <summary>
/// The single argument of a compiled query with one parameter.
/// </summary>
/// <typeparam name="T1">The argument type.</typeparam>
public sealed class DataQueryArgs<T1> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>
	/// Gets the argument placeholder. Reading it inside a query expression emits a SQL parameter;
	/// passing it to <c>Skip</c>, <c>Take</c>, <c>Top</c> or <c>Page</c> marks that paging value as
	/// supplied at execution time. The value itself comes from
	/// <see cref="CompiledDataQuery{TData, TArg, TResult}.Bind(TArg)"/>.
	/// </summary>
	public T1 Value => DataQueryArgs.Placeholder<T1>(0);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value];
}

/// <summary>
/// The arguments of a compiled query with 2 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2];
}

/// <summary>
/// The arguments of a compiled query with 3 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3];
}

/// <summary>
/// The arguments of a compiled query with 4 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
/// <typeparam name="T4">The fourth argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3, T4> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <summary>Gets the fourth argument placeholder.</summary>
	public T4 Value4 => DataQueryArgs.Placeholder<T4>(3);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3, Value4];
}

/// <summary>
/// The arguments of a compiled query with 5 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
/// <typeparam name="T4">The fourth argument type.</typeparam>
/// <typeparam name="T5">The fifth argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3, T4, T5> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <summary>Gets the fourth argument placeholder.</summary>
	public T4 Value4 => DataQueryArgs.Placeholder<T4>(3);

	/// <summary>Gets the fifth argument placeholder.</summary>
	public T5 Value5 => DataQueryArgs.Placeholder<T5>(4);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3, Value4, Value5];
}

/// <summary>
/// The arguments of a compiled query with 6 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
/// <typeparam name="T4">The fourth argument type.</typeparam>
/// <typeparam name="T5">The fifth argument type.</typeparam>
/// <typeparam name="T6">The sixth argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3, T4, T5, T6> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <summary>Gets the fourth argument placeholder.</summary>
	public T4 Value4 => DataQueryArgs.Placeholder<T4>(3);

	/// <summary>Gets the fifth argument placeholder.</summary>
	public T5 Value5 => DataQueryArgs.Placeholder<T5>(4);

	/// <summary>Gets the sixth argument placeholder.</summary>
	public T6 Value6 => DataQueryArgs.Placeholder<T6>(5);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3, Value4, Value5, Value6];
}

/// <summary>
/// The arguments of a compiled query with 7 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
/// <typeparam name="T4">The fourth argument type.</typeparam>
/// <typeparam name="T5">The fifth argument type.</typeparam>
/// <typeparam name="T6">The sixth argument type.</typeparam>
/// <typeparam name="T7">The seventh argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3, T4, T5, T6, T7> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <summary>Gets the fourth argument placeholder.</summary>
	public T4 Value4 => DataQueryArgs.Placeholder<T4>(3);

	/// <summary>Gets the fifth argument placeholder.</summary>
	public T5 Value5 => DataQueryArgs.Placeholder<T5>(4);

	/// <summary>Gets the sixth argument placeholder.</summary>
	public T6 Value6 => DataQueryArgs.Placeholder<T6>(5);

	/// <summary>Gets the seventh argument placeholder.</summary>
	public T7 Value7 => DataQueryArgs.Placeholder<T7>(6);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3, Value4, Value5, Value6, Value7];
}

/// <summary>
/// The arguments of a compiled query with 8 parameters.
/// </summary>
/// <typeparam name="T1">The first argument type.</typeparam>
/// <typeparam name="T2">The second argument type.</typeparam>
/// <typeparam name="T3">The third argument type.</typeparam>
/// <typeparam name="T4">The fourth argument type.</typeparam>
/// <typeparam name="T5">The fifth argument type.</typeparam>
/// <typeparam name="T6">The sixth argument type.</typeparam>
/// <typeparam name="T7">The seventh argument type.</typeparam>
/// <typeparam name="T8">The eighth argument type.</typeparam>
public sealed class DataQueryArgs<T1, T2, T3, T4, T5, T6, T7, T8> : IDataQueryArgs
{
	internal DataQueryArgs() { }

	/// <summary>Gets the first argument placeholder.</summary>
	public T1 Value1 => DataQueryArgs.Placeholder<T1>(0);

	/// <summary>Gets the second argument placeholder.</summary>
	public T2 Value2 => DataQueryArgs.Placeholder<T2>(1);

	/// <summary>Gets the third argument placeholder.</summary>
	public T3 Value3 => DataQueryArgs.Placeholder<T3>(2);

	/// <summary>Gets the fourth argument placeholder.</summary>
	public T4 Value4 => DataQueryArgs.Placeholder<T4>(3);

	/// <summary>Gets the fifth argument placeholder.</summary>
	public T5 Value5 => DataQueryArgs.Placeholder<T5>(4);

	/// <summary>Gets the sixth argument placeholder.</summary>
	public T6 Value6 => DataQueryArgs.Placeholder<T6>(5);

	/// <summary>Gets the seventh argument placeholder.</summary>
	public T7 Value7 => DataQueryArgs.Placeholder<T7>(6);

	/// <summary>Gets the eighth argument placeholder.</summary>
	public T8 Value8 => DataQueryArgs.Placeholder<T8>(7);

	/// <inheritdoc />
	public object?[] ReadSlots() => [Value1, Value2, Value3, Value4, Value5, Value6, Value7, Value8];
}

/// <summary>
/// Recognises argument-slot reads in a query expression, and the paging markers an <see cref="int"/>
/// slot evaluates to.
/// </summary>
/// <remarks>
/// <para>
/// A slot read inside a lambda is an expression node and is never evaluated. A slot passed to
/// <c>Skip</c>, <c>Take</c>, <c>Top</c> or <c>Page</c> is a plain <see cref="int"/>, so the getter
/// has to hand back something recognisable: a reserved negative marker, far below any legal paging
/// value, that the query builder decodes back into the slot index. A template's
/// <see cref="IDataQuery{TData, TResult}.Skip"/> therefore holds the marker; the bound query
/// resolves it.
/// </para>
/// </remarks>
public static class DataQueryArgs
{
	/// <summary>
	/// The largest number of argument slots a compiled query can declare: eight generic
	/// <see cref="DataQueryArgs{T1}"/>-style values, or as many properties on a custom
	/// <see cref="IDataQueryArgs"/> type.
	/// </summary>
	public const int MaxArity = 64;

	// Markers are spaced Stride apart in [int.MinValue, ReservedEnd): one per slot, then one per (slot x slot) pair for
	// Page(index, size). All are far below any legal paging value. The spacing keeps small arithmetic applied to a
	// marker outside the expression tree (Skip(args.Offset + 1)) from landing on another slot's marker: such a value
	// falls between markers and is rejected instead of silently binding the wrong argument.
	private const int Stride = 1 << 16;
	// One stride is left free below the first marker, so subtracting from it does not wrap to a large positive value.
	private const int SingleBase = int.MinValue + Stride;
	private const int ProductBase = SingleBase + (MaxArity * Stride);
	private const int ReservedEnd = ProductBase + (MaxArity * MaxArity * Stride);

	private static readonly ConcurrentDictionary<Type, Registration> _registrations = new();

	/// <summary>
	/// Registers an argument type: the names of its slots, in order, and the factory that builds the
	/// placeholder instance the compiled-query factory receives. The <c>[DataQueryArgs]</c> source
	/// generator emits this call from a module initializer; call it yourself only for a type written
	/// without the generator.
	/// </summary>
	/// <typeparam name="TArgs">The argument type.</typeparam>
	/// <param name="placeholder">
	/// Builds the placeholder. Every <see cref="int"/> slot must hold <see cref="PagingMarker(int)"/>
	/// of its own index; every other slot may hold its default.
	/// </param>
	/// <param name="slotNames">The property names, in the order <see cref="IDataQueryArgs.ReadSlots"/> returns them.</param>
	public static void Register<TArgs>(Func<TArgs> placeholder, params string[] slotNames)
		where TArgs : IDataQueryArgs
	{
		ArgumentNullException.ThrowIfNull(placeholder);
		ArgumentNullException.ThrowIfNull(slotNames);
		if (slotNames.Length > MaxArity)
		{
			throw new ArgumentException($"A compiled query supports at most {MaxArity} argument slots; '{typeof(TArgs).Name}' declares {slotNames.Length}.", nameof(slotNames));
		}

		_registrations[typeof(TArgs)] = new Registration(() => placeholder(), slotNames, null);
	}

	/// <summary>
	/// Registers an argument type with the nullability of each slot, as the <c>[DataQueryArgs]</c> source generator does: a
	/// slot that can hold <see langword="null"/> compares NULL-safely (<c>IS NULL</c> when bound to null), one that cannot
	/// compares with a plain <c>=</c>. The generator reads the annotations at compile time, so the SQL does not depend on
	/// whether the application is trimmed.
	/// </summary>
	/// <typeparam name="TArgs">The argument type.</typeparam>
	/// <param name="placeholder">Builds the placeholder; see <see cref="Register{TArgs}(Func{TArgs}, string[])"/>.</param>
	/// <param name="slotNames">The property names, in the order <see cref="IDataQueryArgs.ReadSlots"/> returns them.</param>
	/// <param name="nullableSlots">Whether each slot, in the same order, can hold <see langword="null"/>.</param>
	public static void Register<TArgs>(Func<TArgs> placeholder, string[] slotNames, bool[] nullableSlots)
		where TArgs : IDataQueryArgs
	{
		ArgumentNullException.ThrowIfNull(placeholder);
		ArgumentNullException.ThrowIfNull(slotNames);
		ArgumentNullException.ThrowIfNull(nullableSlots);
		if (slotNames.Length > MaxArity)
		{
			throw new ArgumentException($"A compiled query supports at most {MaxArity} argument slots; '{typeof(TArgs).Name}' declares {slotNames.Length}.", nameof(slotNames));
		}

		if (nullableSlots.Length != slotNames.Length)
		{
			throw new ArgumentException(
				$"'{typeof(TArgs).Name}' declares {slotNames.Length} slots but {nullableSlots.Length} nullability flags.", nameof(nullableSlots));
		}

		_registrations[typeof(TArgs)] = new Registration(() => placeholder(), slotNames, nullableSlots);
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="argsType"/> was registered, by the
	/// generator or by hand.
	/// </summary>
	public static bool IsRegistered(Type argsType)
	{
		ArgumentNullException.ThrowIfNull(argsType);
		return _registrations.ContainsKey(argsType);
	}

	/// <summary>
	/// Gets the slot names of a registered argument type, in slot order.
	/// </summary>
	/// <exception cref="InvalidOperationException">The type is not registered.</exception>
	public static IReadOnlyList<string> GetSlotNames(Type argsType) => GetRegistration(argsType).SlotNames;

	private static Registration GetRegistration(Type argsType)
	{
		ArgumentNullException.ThrowIfNull(argsType);
		return _registrations.TryGetValue(argsType, out Registration? registration)
			? registration
			: throw new InvalidOperationException(
				$"'{argsType.Name}' is not a registered compiled-query argument type. Mark it [DataQueryArgs] and partial " +
				"with the Xpandables.Generators package referenced, or call DataQueryArgs.Register<T>(placeholder, slotNames).");
	}

	private sealed record Registration(Func<IDataQueryArgs> Placeholder, string[] SlotNames, bool[]? NullableSlots);

	/// <summary>
	/// Returns whether a slot can be bound to <see langword="null"/>: a <see cref="Nullable{T}"/> value, a reference type the
	/// generator saw annotated <c>?</c> or oblivious, or any reference slot of a generic holder or of a type registered
	/// without nullability (unknown is nullable: a longer predicate, never a wrong row).
	/// </summary>
	internal static bool IsNullableSlot(PropertyInfo property, int index)
	{
		Type type = property.PropertyType;
		if (type.IsValueType)
		{
			return Nullable.GetUnderlyingType(type) is not null;
		}

		return property.DeclaringType is not { } declaring
			|| IsGenericHolder(declaring)
			|| !_registrations.TryGetValue(declaring, out Registration? registration)
			|| registration.NullableSlots is not { } flags
			|| flags[index];
	}

	internal static T Placeholder<T>(int index) =>
		typeof(T) == typeof(int) ? (T)(object)PagingMarker(index) : default!;

	/// <summary>
	/// Returns the marker an <see cref="int"/> slot evaluates to when read outside an expression.
	/// </summary>
	/// <param name="index">The zero-based slot index.</param>
	public static int PagingMarker(int index)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(index);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, MaxArity);
		return SingleBase + (index * Stride);
	}

	/// <summary>
	/// Returns the marker for the product of two slots, which is how <c>Page(index, size)</c>
	/// records the offset it will compute at bind time.
	/// </summary>
	internal static int PagingProductMarker(int indexSlot, int sizeSlot) =>
		ProductBase + (((indexSlot * MaxArity) + sizeSlot) * Stride);

	/// <summary>
	/// Decodes a paging value: <see langword="true"/> when it is a marker, giving the slot that
	/// supplies it and, for a <c>Page</c> offset, the slot it is multiplied by (<c>-1</c> otherwise).
	/// </summary>
	public static bool TryGetPagingSlot(int value, out int slot, out int multiplierSlot)
	{
		slot = -1;
		multiplierSlot = -1;
		if (value >= ReservedEnd)
		{
			return false;
		}

		long offset = (long)value - SingleBase;
		if (offset < 0 || offset % Stride != 0)
		{
			return false;
		}

		int index = (int)(offset / Stride);
		if (index < MaxArity)
		{
			slot = index;
			return true;
		}

		int pair = index - MaxArity;
		slot = pair / MaxArity;
		multiplierSlot = pair % MaxArity;
		return true;
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="value"/> lies in the marker range without being a marker:
	/// arithmetic was applied, outside the expression tree, to the marker of <paramref name="slot"/>.
	/// </summary>
	internal static bool IsDerivedFromMarker(int value, out int slot)
	{
		slot = -1;
		if (value >= ReservedEnd || TryGetPagingSlot(value, out _, out _))
		{
			return false;
		}

		int index = Math.Max(0, (int)(((long)value - SingleBase) / Stride));
		slot = index < MaxArity ? index : (index - MaxArity) / MaxArity;
		return true;
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="value"/> is a paging marker.
	/// </summary>
	public static bool IsPagingMarker(int value) => TryGetPagingSlot(value, out _, out _);

	/// <summary>
	/// Resolves a paging value against the bound arguments: a marker becomes the argument (or the
	/// product of two arguments); anything else is returned unchanged.
	/// </summary>
	public static int? ResolvePaging(int? value, IReadOnlyList<object?> arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);

		if (value is not int marker || !TryGetPagingSlot(marker, out int slot, out int multiplierSlot))
		{
			return value;
		}

		int resolved = ToInt32(arguments[slot], slot);
		return multiplierSlot < 0 ? resolved : checked(resolved * ToInt32(arguments[multiplierSlot], multiplierSlot));
	}

	private static int ToInt32(object? argument, int slot) => argument switch
	{
		int i => i,
		null => throw new InvalidOperationException($"Paging argument {slot} is null; a paging value must be an int."),
		_ => Convert.ToInt32(argument, Globalization.CultureInfo.InvariantCulture)
	};

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="member"/> is a slot of an
	/// <see cref="IDataQueryArgs"/> type, and gives its zero-based slot index: the position of the
	/// <c>Value</c>/<c>ValueN</c> property for the generic holders, the property's declaration
	/// order for a custom type.
	/// </summary>
	public static bool TryGetSlot(MemberInfo member, out int index)
	{
		ArgumentNullException.ThrowIfNull(member);

		index = -1;
		if (member is not PropertyInfo property
			|| property.DeclaringType is not { } declaring
			|| !typeof(IDataQueryArgs).IsAssignableFrom(declaring))
		{
			return false;
		}

		if (IsGenericHolder(declaring))
		{
			string name = property.Name;
			if (name == nameof(DataQueryArgs<>.Value))
			{
				index = 0;
				return true;
			}

			if (name.Length == 6
				&& name.StartsWith("Value", StringComparison.Ordinal)
				&& name[5] >= '1' && name[5] <= '8')
			{
				index = name[5] - '1';
				return true;
			}

			return false;
		}

		if (!_registrations.TryGetValue(declaring, out Registration? registration))
		{
			return false;
		}

		index = Array.IndexOf(registration.SlotNames, property.Name);
		return index >= 0;
	}

	private static bool IsGenericHolder(Type type) =>
		type.IsGenericType && type.Namespace == typeof(DataQueryArgs).Namespace && type.Name.StartsWith("DataQueryArgs`", StringComparison.Ordinal);

	/// <summary>
	/// Creates the placeholder instance a compiled-query factory receives, through the factory the
	/// type registered: the real constructor runs, with every <see cref="int"/> slot holding the
	/// paging marker of its index so that <c>Skip(args.PageIndex)</c> can be recognised.
	/// </summary>
	/// <exception cref="InvalidOperationException">The type is not registered.</exception>
	public static TArgs CreatePlaceholder<TArgs>()
		where TArgs : IDataQueryArgs
		=> (TArgs)GetRegistration(typeof(TArgs)).Placeholder();

	/// <summary>
	/// Checks that <see cref="IDataQueryArgs.ReadSlots"/> on the placeholder returns one value per
	/// registered slot, with every <see cref="int"/> value being the paging marker of its own
	/// position — which is how a hand-written reader or placeholder that disagrees with the slot
	/// order is caught before any SQL is produced.
	/// </summary>
	internal static void ValidateReader(IDataQueryArgs placeholder, Type type)
	{
		string[] names = GetRegistration(type).SlotNames;
		object?[] values = placeholder.ReadSlots();

		if (values.Length != names.Length)
		{
			throw new InvalidOperationException(
				$"'{type.Name}.ReadSlots()' returned {values.Length} value(s) for {names.Length} registered slot(s). " +
				"Return one value per slot, in slot order.");
		}

		for (int i = 0; i < names.Length; i++)
		{
			if (values[i] is int value && !Equals(value, PagingMarker(i)))
			{
				throw new InvalidOperationException(
					$"'{type.Name}.ReadSlots()' returns an int at position {i} ('{names[i]}') that is not that slot's paging marker. " +
					"Either the reader lists the slots in a different order than they were registered, or the placeholder " +
					"does not put DataQueryArgs.PagingMarker(i) in its int slots.");
			}
		}
	}

	/// <summary>
	/// Returns <see langword="true"/> when <paramref name="expression"/> is an argument-slot read,
	/// possibly wrapped in conversions, and gives the slot index and the declared argument type.
	/// </summary>
	public static bool TryGetSlot(Expression expression, out int index, [NotNullWhen(true)] out Type? type)
	{
		ArgumentNullException.ThrowIfNull(expression);

		while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
		{
			expression = unary.Operand;
		}

		if (expression is MemberExpression member && TryGetSlot(member.Member, out index))
		{
			type = member.Type;
			return true;
		}

		index = -1;
		type = null;
		return false;
	}

	/// <summary>
	/// Returns <see langword="true"/> when the expression tree contains an argument-slot read anywhere.
	/// </summary>
	public static bool ContainsSlot(Expression expression)
	{
		ArgumentNullException.ThrowIfNull(expression);

		// The common shapes (a literal, a captured local, a member chain, a conversion) are answered without a visitor.
		for (Expression? node = expression; ;)
		{
			switch (node)
			{
				case null or ConstantExpression or ParameterExpression:
					return false;
				case MemberExpression member:
					if (TryGetSlot(member.Member, out _))
					{
						return true;
					}

					node = member.Expression;
					continue;
				case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary:
					node = unary.Operand;
					continue;
				default:
					var visitor = new SlotVisitor();
					visitor.Visit(node);
					return visitor.Found;
			}
		}
	}

	private sealed class SlotVisitor : ExpressionVisitor
	{
		public bool Found { get; private set; }

		protected override Expression VisitMember(MemberExpression node)
		{
			if (!Found && TryGetSlot(node.Member, out _))
			{
				Found = true;
			}

			return base.VisitMember(node);
		}
	}
}
