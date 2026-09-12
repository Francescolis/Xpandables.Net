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
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Marker for the argument holders handed to a compiled-query factory. A property read off one of
/// these types inside a query expression is translated to a SQL parameter placeholder rather than
/// evaluated, so the value can be supplied at execution time.
/// </summary>
/// <remarks>
/// <para>
/// Implement it on your own type to name the arguments after what they are:
/// </para>
/// <code>
/// public sealed record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize) : IDataQueryArgs;
///
/// DataQuery.Compile&lt;Product, ProductFilter, ProductDto&gt;(args =&gt;
///     DataQuery.For&lt;Product&gt;()
///         .Where(p =&gt; p.Price &gt; args.MinPrice &amp;&amp; p.CategoryId == args.CategoryId)
///         .Page(args.PageIndex, args.PageSize)
///         .Select(p =&gt; new ProductDto(p.Id, p.Name)));
/// </code>
/// <para>
/// Every public instance property is a slot. The factory receives an instance created without
/// running a constructor, whose <see cref="int"/> properties hold paging markers; those properties
/// therefore need a setter (<c>set</c> or <c>init</c>) or an auto-property backing field. At
/// execution time <c>Bind(filter)</c> reads the properties of the instance you pass through
/// <see cref="ReadSlots"/>.
/// </para>
/// <para>
/// Mark the type <c>[DataQueryArgs]</c> and <c>partial</c> to have the <c>Xpandables.Generators</c>
/// package emit both pieces at compile time — a <see cref="ReadSlots"/> that lists the properties
/// and a placeholder factory that calls the real constructor — so that nothing is reflected on at
/// run time.
/// </para>
/// </remarks>
public interface IDataQueryArgs
{
	/// <summary>
	/// Returns the slot values, one per public instance property in declaration order.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The default reads the properties through getters compiled once per type when the runtime
	/// can compile code, and through reflection otherwise (Native AOT). Override it to remove that
	/// cost entirely — the body is one line:
	/// </para>
	/// <code>
	/// public object?[] ReadSlots() => [MinPrice, CategoryId, PageIndex, PageSize];
	/// </code>
	/// <para>
	/// <see cref="DataQuery.Compile{TData, TArgs, TResult}(Func{TArgs, DataQuery{TData, TResult}})"/>
	/// checks an override against the property order, so a misplaced value fails at start-up.
	/// </para>
	/// </remarks>
	object?[] ReadSlots() => DataQueryArgs.ReadSlots(this);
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

	// Markers occupy [int.MinValue, int.MinValue + 64 + 64*64): one per slot, then one per
	// (slot x slot) pair for Page(index, size). All are far below any legal paging value.
	private const int SingleBase = int.MinValue;
	private const int ProductBase = int.MinValue + MaxArity;

	private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _slotsByType = new();
	private static readonly ConcurrentDictionary<Type, Func<IDataQueryArgs, object?[]>> _readersByType = new();
	private static readonly ConcurrentDictionary<Type, Func<IDataQueryArgs>> _placeholderFactories = new();

	/// <summary>
	/// Registers the factory that builds the placeholder instance of <typeparamref name="TArgs"/>,
	/// replacing the reflection-based construction. Called by the code the
	/// <c>[DataQueryArgs]</c> source generator emits; a hand-written factory must return an
	/// instance whose <see cref="int"/> properties hold <see cref="PagingMarker(int)"/> of their slot.
	/// </summary>
	public static void RegisterPlaceholder<TArgs>(Func<TArgs> factory)
		where TArgs : IDataQueryArgs
	{
		ArgumentNullException.ThrowIfNull(factory);
		_placeholderFactories[typeof(TArgs)] = () => factory();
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
		return SingleBase + index;
	}

	/// <summary>
	/// Returns the marker for the product of two slots, which is how <c>Page(index, size)</c>
	/// records the offset it will compute at bind time.
	/// </summary>
	internal static int PagingProductMarker(int indexSlot, int sizeSlot) =>
		ProductBase + (indexSlot * MaxArity) + sizeSlot;

	/// <summary>
	/// Decodes a paging value: <see langword="true"/> when it is a marker, giving the slot that
	/// supplies it and, for a <c>Page</c> offset, the slot it is multiplied by (<c>-1</c> otherwise).
	/// </summary>
	public static bool TryGetPagingSlot(int value, out int slot, out int multiplierSlot)
	{
		if (value >= SingleBase && value < ProductBase)
		{
			slot = value - SingleBase;
			multiplierSlot = -1;
			return true;
		}

		if (value >= ProductBase && value < ProductBase + (MaxArity * MaxArity))
		{
			int offset = value - ProductBase;
			slot = offset / MaxArity;
			multiplierSlot = offset % MaxArity;
			return true;
		}

		slot = -1;
		multiplierSlot = -1;
		return false;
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

		index = Array.IndexOf(GetSlots(declaring), property);
		if (index < 0)
		{
			// The expression may reference the property through a base type or an interface map;
			// match on name as a fallback.
			PropertyInfo[] slots = GetSlots(declaring);
			for (int i = 0; i < slots.Length; i++)
			{
				if (slots[i].Name == property.Name)
				{
					index = i;
					break;
				}
			}
		}

		return index >= 0;
	}

	private static bool IsGenericHolder(Type type) =>
		type.IsGenericType && type.Namespace == typeof(DataQueryArgs).Namespace && type.Name.StartsWith("DataQueryArgs`", StringComparison.Ordinal);

	/// <summary>
	/// Gets the slots of a custom <see cref="IDataQueryArgs"/> type: its public instance readable
	/// properties, in declaration order.
	/// </summary>
	[UnconditionalSuppressMessage("Trimming", "IL2070:UnrecognizedReflectionPattern",
		Justification = "Reached only for a type that was a TArgs of DataQuery.Compile, whose annotation preserves the public properties.")]
	public static PropertyInfo[] GetSlots(Type argsType)
	{
		ArgumentNullException.ThrowIfNull(argsType);
		return _slotsByType.GetOrAdd(argsType, static type =>
		{
			// GetProperties returns the members in metadata order - the declaration order - on both
			// CoreCLR and Native AOT, and that is the order the [DataQueryArgs] generator emits.
			// Sorting by MetadataToken would make it explicit, but the token is not available under
			// Native AOT, where the read throws.
			PropertyInfo[] properties = type
				.GetProperties(BindingFlags.Public | BindingFlags.Instance)
				.Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
				.ToArray();

			if (properties.Length > MaxArity)
			{
				throw new NotSupportedException($"'{type.Name}' declares {properties.Length} properties; a compiled query supports at most {MaxArity} argument slots.");
			}

			return properties;
		});
	}

	/// <summary>
	/// Creates the placeholder instance a compiled-query factory receives: no constructor runs, and
	/// every <see cref="int"/> property holds the paging marker of its slot so that
	/// <c>Skip(args.PageIndex)</c> can be recognised.
	/// </summary>
	/// <exception cref="InvalidOperationException">
	/// An <see cref="int"/> property can be neither set nor written through an auto-property backing
	/// field. Such a property could reach <c>Skip</c> as a plain <c>0</c> and silently page wrong.
	/// </exception>
	[UnconditionalSuppressMessage("Trimming", "IL2072:UnrecognizedReflectionPattern",
		Justification = "The TArgs annotation on DataQuery.Compile preserves the public properties and the non-public fields read here.")]
	public static TArgs CreatePlaceholder<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicFields | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors)] TArgs>()
		where TArgs : IDataQueryArgs
	{
		Type type = typeof(TArgs);

		// A generated (or registered) factory runs the real constructor with the markers in place:
		// no uninitialised object, no backing-field write.
		if (_placeholderFactories.TryGetValue(type, out Func<IDataQueryArgs>? factory))
		{
			return (TArgs)factory();
		}

		object instance = RuntimeHelpers.GetUninitializedObject(type);
		PropertyInfo[] slots = GetSlots(type);

		for (int i = 0; i < slots.Length; i++)
		{
			PropertyInfo property = slots[i];
			if (property.PropertyType != typeof(int))
			{
				continue;
			}

			object marker = PagingMarker(i);
			if (property.SetMethod is not null)
			{
				property.SetValue(instance, marker);
				continue;
			}

			FieldInfo? backingField = type.GetField($"<{property.Name}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
			if (backingField is null)
			{
				throw new InvalidOperationException(
					$"'{type.Name}.{property.Name}' is an int property without a setter or an auto-property backing field, " +
					"so it cannot carry a paging marker. Give it a set or init accessor.");
			}

			backingField.SetValue(instance, marker);
		}

		return (TArgs)instance;
	}

	/// <summary>
	/// Reads the slots of a custom <see cref="IDataQueryArgs"/> instance into the argument array a
	/// bound query consumes: the default body of <see cref="IDataQueryArgs.ReadSlots"/>.
	/// </summary>
	/// <remarks>
	/// The reader is built once per type. With a JIT it is a single compiled lambda that fills the
	/// array — about as fast as a hand-written override; under Native AOT, where no code can be
	/// generated, it falls back to <see cref="PropertyInfo.GetValue(object)"/>, roughly 10 ns per
	/// property.
	/// </remarks>
	[UnconditionalSuppressMessage("Trimming", "IL2072:UnrecognizedReflectionPattern",
		Justification = "Reached only for a TArgs of DataQuery.Compile, whose annotation preserves the public properties.")]
	public static object?[] ReadSlots(IDataQueryArgs args)
	{
		ArgumentNullException.ThrowIfNull(args);
		return _readersByType.GetOrAdd(args.GetType(), static type => BuildReader(type))(args);
	}

	[UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
		Justification = "The Expression.Compile path runs only when RuntimeFeature.IsDynamicCodeSupported; AOT takes the reflection path.")]
	private static Func<IDataQueryArgs, object?[]> BuildReader(Type type)
	{
		PropertyInfo[] slots = GetSlots(type);

		if (!RuntimeFeature.IsDynamicCodeSupported)
		{
			return args =>
			{
				var values = new object?[slots.Length];
				for (int i = 0; i < values.Length; i++)
				{
					values[i] = slots[i].GetValue(args);
				}

				return values;
			};
		}

		// args => new object?[] { (object)((T)args).P1, (object)((T)args).P2, ... }
		ParameterExpression parameter = Expression.Parameter(typeof(IDataQueryArgs), "args");
		UnaryExpression typed = Expression.Convert(parameter, type);
		var reads = new Expression[slots.Length];
		for (int i = 0; i < reads.Length; i++)
		{
			reads[i] = Expression.Convert(Expression.Property(typed, slots[i]), typeof(object));
		}

		NewArrayExpression body = Expression.NewArrayInit(typeof(object), reads);
		return Expression.Lambda<Func<IDataQueryArgs, object?[]>>(body, parameter).Compile();
	}

	/// <summary>
	/// Checks that <see cref="IDataQueryArgs.ReadSlots"/> on the placeholder instance returns one
	/// value per slot, with each <see cref="int"/> slot's paging marker at its own position — which
	/// is how a hand-written override that lists the properties in the wrong order is caught.
	/// </summary>
	internal static void ValidateReader(IDataQueryArgs placeholder, Type type)
	{
		PropertyInfo[] slots = GetSlots(type);
		object?[] values = placeholder.ReadSlots();

		if (values.Length != slots.Length)
		{
			throw new InvalidOperationException(
				$"'{type.Name}.ReadSlots()' returned {values.Length} value(s) for {slots.Length} public properties. " +
				"Return one value per property, in declaration order.");
		}

		for (int i = 0; i < slots.Length; i++)
		{
			if (slots[i].PropertyType == typeof(int) && !Equals(values[i], PagingMarker(i)))
			{
				throw new InvalidOperationException(
					$"'{type.Name}.ReadSlots()' does not return '{slots[i].Name}' at position {i}. " +
					"Return the properties in declaration order.");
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
		var visitor = new SlotVisitor();
		visitor.Visit(expression);
		return visitor.Found;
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
