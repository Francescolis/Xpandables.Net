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
using System.Linq.Expressions;
using System.Reflection;

namespace System.Collections.Generic;

/// <summary>
/// One column of a keyset cursor (the key or the tie-breaker): formats and parses its value, compares a row with an
/// applied value, and orders rows by it, as an expression for a query provider or with its delegate in memory.
/// </summary>
internal abstract class CursorKey<TSource>
{
	internal abstract LambdaExpression Selector { get; }

	internal abstract Type KeyType { get; }

	/// <summary>The column of <paramref name="row"/>, formatted invariantly.</summary>
	internal abstract string Format(TSource row);

	/// <summary>Parses a formatted value. Throws the parse's <see cref="FormatException"/>, <see cref="OverflowException"/>
	/// or <see cref="ArgumentException"/>.</summary>
	internal abstract object Parse(string text);

	/// <summary>Compares the column of <paramref name="row"/> with an applied value, as the in-memory order does.</summary>
	internal abstract int Compare(TSource row, object applied);

	/// <summary><c>column(row) {comparison} applied</c>, for a query provider.</summary>
	internal abstract Expression Compare(ParameterExpression row, object applied, ExpressionType comparison);

	internal abstract IOrderedQueryable<TSource> OrderBy(IQueryable<TSource> query, bool descending);

	internal abstract IOrderedQueryable<TSource> ThenBy(IOrderedQueryable<TSource> query, bool descending);

	internal abstract IOrderedEnumerable<TSource> OrderBy(IEnumerable<TSource> rows, bool descending);

	internal abstract IOrderedEnumerable<TSource> ThenBy(IOrderedEnumerable<TSource> rows, bool descending);
}

/// <summary>A cursor column of type <typeparamref name="TKey"/>.</summary>
/// <remarks>The expressions are built from the selector's body and never compiled here: a query provider translates
/// them; an in-memory query is read with the delegate the caller gave. Strings compare with <c>string.Compare</c> in an
/// expression (the database's collation) and ordinally in memory; enums compare as their underlying type.</remarks>
internal sealed class CursorKey<TSource, TKey> : CursorKey<TSource>
{
	// The expression is translated by a query provider, never run: the culture of string.Compare is the database's collation.
#pragma warning disable CA1309, CA1310
	private static readonly MethodInfo s_stringCompare =
		((MethodCallExpression)((Expression<Func<string, string, int>>)((left, right) => string.Compare(left, right))).Body).Method;
#pragma warning restore CA1309, CA1310

	private static readonly MemberInfo s_value = ((MemberExpression)((Expression<Func<Box, TKey>>)(box => box.Value)).Body).Member;

	private static readonly IComparer<TKey> s_comparer =
		typeof(TKey) == typeof(string) ? (IComparer<TKey>)(object)StringComparer.Ordinal : Comparer<TKey>.Default;

	// The key types a query compares and a token converts: the numbers, strings, enums (whose type code is their
	// underlying type's), Guid and the date and time types. bool and char have no order a query can compare.
	private static readonly bool s_isOrdered = Type.GetTypeCode(typeof(TKey)) switch
	{
		TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
			or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal
			or TypeCode.DateTime or TypeCode.String => true,
		_ => typeof(TKey) == typeof(Guid) || typeof(TKey) == typeof(DateTimeOffset) || typeof(TKey) == typeof(DateOnly)
			|| typeof(TKey) == typeof(TimeOnly) || typeof(TKey) == typeof(TimeSpan)
	};

	private readonly Expression<Func<TSource, TKey>> _selector;
	private readonly Func<TSource, TKey> _keyOf;
	private readonly Func<TKey?, string?>? _formatter;
	private readonly Func<string?, TKey?>? _parser;

	internal CursorKey(
		Expression<Func<TSource, TKey>> selector,
		Func<TSource, TKey> keyOf,
		Func<TKey?, string?>? formatter,
		Func<string?, TKey?>? parser)
	{
		if (Nullable.GetUnderlyingType(typeof(TKey)) is not null)
		{
			throw new NotSupportedException(
				$"A cursor key has a value on every row; '{typeof(TKey)}' is nullable: page by a column that is never null.");
		}

		if (!s_isOrdered)
		{
			throw new NotSupportedException(
				$"'{typeof(TKey)}' is not a supported cursor key type: a cursor key is a number, a string, a Guid, an enum, or a " +
				"date or time type (bool and char have no order a query can compare). WithFormatter(...)/WithParser(...) change " +
				"how a supported key is written in the token.");
		}

		_selector = selector;
		_keyOf = keyOf;
		_formatter = formatter;
		_parser = parser;
	}

	internal override LambdaExpression Selector => _selector;

	internal override Type KeyType => typeof(TKey);

	internal override string Format(TSource row)
	{
		TKey key = _keyOf(row);
		return (_formatter is null ? CursorTokenConverter<TKey>.Format(key) : _formatter(key))
			?? throw new InvalidOperationException("The cursor key of the last row of the page is null: page by a column that is never null.");
	}

	internal override object Parse(string text) =>
		(_parser is null ? CursorTokenConverter<TKey>.Parse(text) : (object?)_parser(text))
		?? throw new FormatException("The cursor key of the continuation token reads as null.");

	internal override int Compare(TSource row, object applied) => s_comparer.Compare(_keyOf(row), (TKey)applied);

	internal override Expression Compare(ParameterExpression row, object applied, ExpressionType comparison)
	{
		Expression left = new ParameterReplacer(_selector.Parameters[0], row).Visit(_selector.Body);

		// A member of a constant object, as a captured variable is: a provider sends it as a parameter (one plan per query
		// shape, not one per page).
		Expression right = Expression.MakeMemberAccess(Expression.Constant(new Box((TKey)applied)), s_value);

		if (typeof(TKey) == typeof(string))
		{
			return Expression.MakeBinary(comparison, Expression.Call(s_stringCompare, left, right), Expression.Constant(0));
		}

		if (typeof(TKey).IsEnum)
		{
			Type underlying = Enum.GetUnderlyingType(typeof(TKey));
			return Expression.MakeBinary(comparison, Expression.Convert(left, underlying), Expression.Convert(right, underlying));
		}

		return Expression.MakeBinary(comparison, left, right);
	}

	internal override IOrderedQueryable<TSource> OrderBy(IQueryable<TSource> query, bool descending) =>
		descending ? Queryable.OrderByDescending(query, _selector) : Queryable.OrderBy(query, _selector);

	internal override IOrderedQueryable<TSource> ThenBy(IOrderedQueryable<TSource> query, bool descending) =>
		descending ? Queryable.ThenByDescending(query, _selector) : Queryable.ThenBy(query, _selector);

	internal override IOrderedEnumerable<TSource> OrderBy(IEnumerable<TSource> rows, bool descending) =>
		descending ? rows.OrderByDescending(_keyOf, s_comparer) : rows.OrderBy(_keyOf, s_comparer);

	internal override IOrderedEnumerable<TSource> ThenBy(IOrderedEnumerable<TSource> rows, bool descending) =>
		descending ? rows.ThenByDescending(_keyOf, s_comparer) : rows.ThenBy(_keyOf, s_comparer);

	// The applied value, read by the provider as a member of a constant.
	private sealed class Box(TKey value)
	{
		public TKey Value { get; } = value;
	}
}

/// <summary>Puts the row parameter of a predicate in place of a selector's own parameter.</summary>
internal sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
{
	protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}
