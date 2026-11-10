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

namespace System.Collections.Generic;

/// <summary>
/// Determines the direction in which a cursor-based pagination query advances.
/// </summary>
public enum CursorDirection
{
	/// <summary>
	/// The cursor moves forward: ascending order, greater-than semantics.
	/// </summary>
	Forward = 0,

	/// <summary>
	/// The cursor moves backward: descending order, less-than semantics.
	/// </summary>
	Backward = 1
}

/// <summary>
/// The keyset (cursor) of a query: the key that orders its rows, the tie-breaker that orders rows with an equal key, the
/// direction, and the position a page starts after.
/// </summary>
/// <remarks>
/// <para>Passed to an <see cref="IQueryable{T}"/> entry point of <see cref="AsyncPagedEnumerable"/> with a query that ends
/// with <c>Take(pageSize)</c>, the options page the query: the rows after <see cref="AppliedToken"/>
/// (<c>key &gt; a</c>, or <c>(key &gt; a) OR (key = a AND tieBreaker &gt; b)</c> with a tie-breaker; <c>&lt;</c>
/// backward; the last comparison inclusive when <see cref="IsInclusive"/>), ordered by the key then the tie-breaker,
/// <c>pageSize + 1</c> of them read. The extra row proves a next page and is not yielded. The continuation token
/// (<see cref="FormatToken"/>) is the cursor of the last row yielded, or, when <see cref="IsInclusive"/>, of that extra
/// row: an inclusive page starts at its applied row, so the next page starts at the first row this page did not
/// yield.</para>
/// <para>For a query provider the filter and the order are expressions built from the selectors' bodies; an in-memory
/// query (<c>AsQueryable()</c>) is filtered and ordered with the selector delegates, without compiling an expression.</para>
/// </remarks>
/// <typeparam name="TSource">The type of the rows.</typeparam>
public sealed class CursorOptions<TSource>
{
	private readonly CursorKey<TSource> _key;
	private readonly CursorKey<TSource>? _tieBreaker;
	private readonly object? _appliedKey;
	private readonly object? _appliedTieBreaker;

	internal CursorOptions(
		CursorKey<TSource> key,
		CursorKey<TSource>? tieBreaker,
		bool isUnique,
		CursorDirection direction,
		bool isInclusive,
		ContinuationToken? appliedToken)
	{
		_key = key;
		_tieBreaker = tieBreaker;
		IsUnique = isUnique;
		Direction = direction;
		IsInclusive = isInclusive;
		if (appliedToken is { } token)
		{
			(_appliedKey, _appliedTieBreaker) = Read(token);
			AppliedToken = token;
		}
	}

	/// <summary>Gets the expression that selects the key of a row.</summary>
	public LambdaExpression KeySelector => _key.Selector;

	/// <summary>Gets the type of the key.</summary>
	public Type CursorType => _key.KeyType;

	/// <summary>Gets the expression that selects the tie-breaker of a row, or <see langword="null"/> for a unique key.</summary>
	public LambdaExpression? TieBreakerSelector => _tieBreaker?.Selector;

	/// <summary>Gets a value indicating whether the key was declared unique (<c>Unique()</c>).</summary>
	public bool IsUnique { get; }

	/// <summary>Gets the direction of the pages.</summary>
	public CursorDirection Direction { get; }

	/// <summary>Gets a value indicating whether the row at <see cref="AppliedToken"/> starts the page (otherwise the page
	/// starts after it).</summary>
	public bool IsInclusive { get; }

	/// <summary>Gets the position the page starts after, or <see langword="null"/> for the first page.</summary>
	public ContinuationToken? AppliedToken { get; }

	/// <summary>Returns the same cursor positioned at <paramref name="token"/>.</summary>
	/// <param name="token">A cursor token of this cursor, or <see langword="null"/> for the first page.</param>
	/// <returns>A copy of these options with <see cref="AppliedToken"/> set.</returns>
	/// <exception cref="CursorTokenException">The token is not a cursor token, has a tie-breaker this cursor lacks (or lacks
	/// one it has), or its key or tie-breaker does not parse as this cursor's.</exception>
	public CursorOptions<TSource> WithAppliedToken(ContinuationToken? token) =>
		new(_key, _tieBreaker, IsUnique, Direction, IsInclusive, token);

	/// <summary>Reads a continuation token a client sent back, and checks its shape: a cursor token, with a tie-breaker
	/// exactly when this cursor has one, whose key and tie-breaker parse as this cursor's.</summary>
	/// <remarks>A token of another cursor with the same shape (the same key and tie-breaker types) is not detected. Signing
	/// each cursor's tokens with its own protector key binds a token to its cursor: a token of another cursor then fails
	/// verification.</remarks>
	/// <param name="token">The token's text; <see langword="null"/> or empty for the first page.</param>
	/// <param name="protector">Verifies the token's signature; <see langword="null"/> reads an unsigned token.</param>
	/// <returns>The token, or <see langword="null"/> for the first page.</returns>
	/// <exception cref="CursorTokenException">The token cannot be read or verified, or its shape is not this cursor's.</exception>
	public ContinuationToken? ParseToken(string? token, ICursorTokenProtector? protector = null)
	{
		if (string.IsNullOrEmpty(token))
		{
			return null;
		}

		ContinuationToken parsed = ContinuationToken.Parse(token, protector);
		_ = Read(parsed);
		return parsed;
	}

	/// <summary>Writes the continuation token positioned at <paramref name="row"/>: the next page starts after it, or at it
	/// when <see cref="IsInclusive"/>.</summary>
	/// <param name="row">The row the token positions at.</param>
	/// <param name="protector">Signs the token; <see langword="null"/> writes it unsigned.</param>
	/// <returns>The token's text: the row's key and tie-breaker, formatted invariantly.</returns>
	/// <exception cref="InvalidOperationException">The row's key or tie-breaker is null, a custom formatter returns null, or
	/// the token would be longer than <see cref="ContinuationToken.MaxLength"/>.</exception>
	public string FormatToken(TSource row, ICursorTokenProtector? protector = null) =>
		ContinuationToken.ForCursor(_key.Format(row), _tieBreaker?.Format(row)).Format(protector);

	/// <summary>The page of a query provider: the rows after the applied token, ordered, at most <paramref name="count"/>.</summary>
	internal IQueryable<TSource> ApplyTo(IQueryable<TSource> query, int count)
	{
		bool descending = Direction == CursorDirection.Backward;
		if (_appliedKey is not null)
		{
			ParameterExpression row = Expression.Parameter(typeof(TSource), "row");
			query = Queryable.Where(query, Expression.Lambda<Func<TSource, bool>>(After(row, descending), row));
		}

		IOrderedQueryable<TSource> ordered = _key.OrderBy(query, descending);
		if (_tieBreaker is not null)
		{
			ordered = _tieBreaker.ThenBy(ordered, descending);
		}

		return Queryable.Take(ordered, count);
	}

	/// <summary>The page of an in-memory query, read with the delegates.</summary>
	internal List<TSource> ReadInMemory(IEnumerable<TSource> rows, int count)
	{
		bool descending = Direction == CursorDirection.Backward;
		if (_appliedKey is not null)
		{
			rows = rows.Where(row => IsAfter(row, descending));
		}

		IOrderedEnumerable<TSource> ordered = _key.OrderBy(rows, descending);
		if (_tieBreaker is not null)
		{
			ordered = _tieBreaker.ThenBy(ordered, descending);
		}

		return [.. ordered.Take(count)];
	}

	// (key > a) or (key = a and tieBreaker > b); < backward; the last comparison inclusive when IsInclusive.
	private Expression After(ParameterExpression row, bool descending)
	{
		ExpressionType strict = descending ? ExpressionType.LessThan : ExpressionType.GreaterThan;
		ExpressionType last = !IsInclusive ? strict
			: descending ? ExpressionType.LessThanOrEqual
			: ExpressionType.GreaterThanOrEqual;

		if (_tieBreaker is null)
		{
			return _key.Compare(row, _appliedKey!, last);
		}

		return Expression.OrElse(
			_key.Compare(row, _appliedKey!, strict),
			Expression.AndAlso(
				_key.Compare(row, _appliedKey!, ExpressionType.Equal),
				_tieBreaker.Compare(row, _appliedTieBreaker!, last)));
	}

	private bool IsAfter(TSource row, bool descending)
	{
		int sign = descending ? -1 : 1;
		int key = sign * Math.Sign(_key.Compare(row, _appliedKey!));
		if (_tieBreaker is null)
		{
			return IsInclusive ? key >= 0 : key > 0;
		}

		if (key != 0)
		{
			return key > 0;
		}

		int tieBreaker = sign * Math.Sign(_tieBreaker.Compare(row, _appliedTieBreaker!));
		return IsInclusive ? tieBreaker >= 0 : tieBreaker > 0;
	}

	private (object Key, object? TieBreaker) Read(ContinuationToken token)
	{
		if (token.Kind != ContinuationTokenKind.Cursor)
		{
			throw new CursorTokenException("Only a cursor continuation token can position a keyset page.");
		}

		if ((token.TieBreaker is null) != (_tieBreaker is null))
		{
			throw new CursorTokenException("The continuation token was not issued for this cursor: its tie-breaker does not match.");
		}

		try
		{
			return (_key.Parse(token.Key!), token.TieBreaker is null ? null : _tieBreaker!.Parse(token.TieBreaker));
		}
		catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
		{
			throw new CursorTokenException("The cursor of the continuation token does not read as the key of this cursor.", exception);
		}
	}
}

/// <summary>
/// Factory helpers for creating <see cref="CursorOptions{TSource}"/> instances.
/// </summary>
public static class CursorOptions
{
	/// <summary>
	/// Creates the options of a cursor over a unique key (for a key that repeats, use
	/// <see cref="For{TSource}"/><c>.WithKey(…).ThenBy(…)</c>).
	/// </summary>
	/// <typeparam name="TSource">The type of the rows.</typeparam>
	/// <typeparam name="TCursor">The type of the key.</typeparam>
	/// <param name="selector">Selects the key of a row, for a query provider.</param>
	/// <param name="keyOf">The same selector as a delegate: the library reads the key of a row with it, and pages an
	/// in-memory query with it, without compiling <paramref name="selector"/>.</param>
	/// <param name="direction">The direction of the pages.</param>
	/// <param name="isInclusive">Whether the row at the applied token starts the page.</param>
	/// <param name="formatter">Formats a key as the token's string; <see langword="null"/> for the invariant default.</param>
	/// <param name="parser">Parses the token's string as a key; <see langword="null"/> for the invariant default. A parser
	/// rejects a string by throwing <see cref="FormatException"/>, <see cref="OverflowException"/> or
	/// <see cref="ArgumentException"/>, which a token read turns into a <see cref="CursorTokenException"/> (a client's bad
	/// request); any other exception escapes as a server error.</param>
	/// <returns>The options.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="selector"/> or <paramref name="keyOf"/> is null.</exception>
	/// <exception cref="NotSupportedException"><typeparamref name="TCursor"/> is nullable, or is not a number, a string, a
	/// <see cref="Guid"/>, an enum, or a date or time type.</exception>
	public static CursorOptions<TSource> Create<TSource, TCursor>(
		Expression<Func<TSource, TCursor>> selector,
		Func<TSource, TCursor> keyOf,
		CursorDirection direction = CursorDirection.Forward,
		bool isInclusive = false,
		Func<TCursor?, string?>? formatter = null,
		Func<string?, TCursor?>? parser = null)
	{
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentNullException.ThrowIfNull(keyOf);

		return new CursorOptions<TSource>(
			new CursorKey<TSource, TCursor>(selector, keyOf, formatter, parser), null, isUnique: true, direction, isInclusive, null);
	}

	/// <summary>
	/// Creates a new first-stage fluent builder for the specified source type.
	/// </summary>
	/// <typeparam name="TSource">The type of the rows.</typeparam>
	/// <returns>A new <see cref="CursorOptionsBuilder{TSource}"/> instance.</returns>
	public static CursorOptionsBuilder<TSource> For<TSource>() => new();
}

/// <summary>
/// A first-stage fluent builder for creating <see cref="CursorOptions{TSource}"/> instances.
/// </summary>
/// <typeparam name="TSource">The type of the rows.</typeparam>
/// <remarks>Obtain an instance via <see cref="CursorOptions.For{TSource}"/>.</remarks>
public readonly record struct CursorOptionsBuilder<TSource>
{
	/// <summary>
	/// Specifies the key and advances the builder to the second stage.
	/// </summary>
	/// <typeparam name="TCursor">The type of the key.</typeparam>
	/// <param name="selector">Selects the key of a row, for a query provider.</param>
	/// <param name="keyOf">The same selector as a delegate (see <see cref="CursorOptions.Create{TSource, TCursor}"/>).</param>
	/// <returns>A <see cref="CursorOptionsBuilder{TSource, TCursor}"/> with the key set.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="selector"/> or <paramref name="keyOf"/> is null.</exception>
	public CursorOptionsBuilder<TSource, TCursor> WithKey<TCursor>(Expression<Func<TSource, TCursor>> selector, Func<TSource, TCursor> keyOf)
	{
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentNullException.ThrowIfNull(keyOf);
		return new(selector, keyOf);
	}
}

/// <summary>
/// A second-stage fluent builder for creating <see cref="CursorOptions{TSource}"/> instances.
/// </summary>
/// <typeparam name="TSource">The type of the rows.</typeparam>
/// <typeparam name="TCursor">The type of the key.</typeparam>
/// <remarks>A key that repeats needs a tie-breaker (<see cref="ThenBy{TTieBreaker}"/>, a unique column such as the
/// primary key), or the declaration that it does not repeat (<see cref="Unique"/>): <see cref="Build"/> refuses neither.</remarks>
public readonly record struct CursorOptionsBuilder<TSource, TCursor>
{
	internal CursorOptionsBuilder(Expression<Func<TSource, TCursor>> selector, Func<TSource, TCursor> keyOf)
	{
		Selector = selector;
		KeyOf = keyOf;
	}

	private Expression<Func<TSource, TCursor>>? Selector { get; init; }

	private Func<TSource, TCursor>? KeyOf { get; init; }

	private CursorKey<TSource>? TieBreaker { get; init; }

	private bool IsUnique { get; init; }

	private CursorDirection Direction { get; init; }

	private bool IsInclusive { get; init; }

	private ContinuationToken? AppliedToken { get; init; }

	private Func<TCursor?, string?>? Formatter { get; init; }

	private Func<string?, TCursor?>? Parser { get; init; }

	/// <summary>Sets the cursor direction to <see cref="CursorDirection.Forward"/>.</summary>
	/// <returns>A new builder with the direction set to forward.</returns>
	public CursorOptionsBuilder<TSource, TCursor> Forward() => this with { Direction = CursorDirection.Forward };

	/// <summary>Sets the cursor direction to <see cref="CursorDirection.Backward"/>.</summary>
	/// <returns>A new builder with the direction set to backward.</returns>
	public CursorOptionsBuilder<TSource, TCursor> Backward() => this with { Direction = CursorDirection.Backward };

	/// <summary>Sets the cursor direction.</summary>
	/// <param name="direction">The direction to apply.</param>
	/// <returns>A new builder with the specified direction.</returns>
	public CursorOptionsBuilder<TSource, TCursor> WithDirection(CursorDirection direction) => this with { Direction = direction };

	/// <summary>Makes the row at the applied token start the page.</summary>
	/// <returns>A new builder with inclusive comparison enabled.</returns>
	public CursorOptionsBuilder<TSource, TCursor> Inclusive() => this with { IsInclusive = true };

	/// <summary>Declares that no two rows share a key: the cursor needs no tie-breaker.</summary>
	/// <returns>A new builder with the key declared unique.</returns>
	public CursorOptionsBuilder<TSource, TCursor> Unique() => this with { IsUnique = true };

	/// <summary>Orders rows that share a key by a second, unique column.</summary>
	/// <typeparam name="TTieBreaker">The type of the tie-breaker.</typeparam>
	/// <param name="selector">Selects the tie-breaker of a row, for a query provider.</param>
	/// <param name="tieBreakerOf">The same selector as a delegate.</param>
	/// <returns>A new builder with the tie-breaker set.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="selector"/> or <paramref name="tieBreakerOf"/> is null.</exception>
	/// <exception cref="NotSupportedException"><typeparamref name="TTieBreaker"/> is nullable, or is not a number, a string,
	/// a <see cref="Guid"/>, an enum, or a date or time type.</exception>
	public CursorOptionsBuilder<TSource, TCursor> ThenBy<TTieBreaker>(
		Expression<Func<TSource, TTieBreaker>> selector,
		Func<TSource, TTieBreaker> tieBreakerOf)
	{
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentNullException.ThrowIfNull(tieBreakerOf);
		return this with { TieBreaker = new CursorKey<TSource, TTieBreaker>(selector, tieBreakerOf, null, null) };
	}

	/// <summary>Sets the position the page starts after.</summary>
	/// <param name="token">A cursor token of this cursor, or <see langword="null"/> for the first page.</param>
	/// <returns>A new builder with the applied token set.</returns>
	public CursorOptionsBuilder<TSource, TCursor> WithAppliedToken(ContinuationToken? token) => this with { AppliedToken = token };

	/// <summary>Sets a custom key formatter.</summary>
	/// <param name="formatter">A function that formats a key as the token's string.</param>
	/// <returns>A new builder with the custom formatter applied.</returns>
	public CursorOptionsBuilder<TSource, TCursor> WithFormatter(Func<TCursor?, string?> formatter)
	{
		ArgumentNullException.ThrowIfNull(formatter);
		return this with { Formatter = formatter };
	}

	/// <summary>Sets a custom key parser.</summary>
	/// <param name="parser">A function that parses the token's string as a key. It rejects a string by throwing
	/// <see cref="FormatException"/>, <see cref="OverflowException"/> or <see cref="ArgumentException"/>, which a token read
	/// turns into a <see cref="CursorTokenException"/> (a client's bad request); any other exception escapes as a server
	/// error.</param>
	/// <returns>A new builder with the custom parser applied.</returns>
	public CursorOptionsBuilder<TSource, TCursor> WithParser(Func<string?, TCursor?> parser)
	{
		ArgumentNullException.ThrowIfNull(parser);
		return this with { Parser = parser };
	}

	/// <summary>
	/// Builds and returns the configured <see cref="CursorOptions{TSource}"/> instance.
	/// </summary>
	/// <returns>A <see cref="CursorOptions{TSource}"/> configured from the current builder state.</returns>
	/// <exception cref="InvalidOperationException">The builder was not started with <c>WithKey</c>, or the key has neither a
	/// tie-breaker nor the <see cref="Unique"/> declaration.</exception>
	/// <exception cref="NotSupportedException">The key type is nullable, or is not a number, a string, a
	/// <see cref="Guid"/>, an enum, or a date or time type.</exception>
	/// <exception cref="CursorTokenException">The applied token is not a token of this cursor.</exception>
	public CursorOptions<TSource> Build()
	{
		if (Selector is null || KeyOf is null)
		{
			throw new InvalidOperationException("Start the builder with CursorOptions.For<TSource>().WithKey(selector, keyOf).");
		}

		if (TieBreaker is null && !IsUnique)
		{
			throw new InvalidOperationException(
				"A cursor key that repeats skips or repeats rows at a page boundary: add a tie-breaker with ThenBy(...) " +
				"(a unique column, such as the primary key), or declare the key unique with Unique().");
		}

		return new CursorOptions<TSource>(
			new CursorKey<TSource, TCursor>(Selector, KeyOf, Formatter, Parser), TieBreaker, IsUnique, Direction, IsInclusive, AppliedToken);
	}

	/// <summary>
	/// Converts the builder to a <see cref="CursorOptions{TSource}"/> instance by calling <see cref="Build"/>. Alternate
	/// for the implicit conversion operator.
	/// </summary>
	/// <returns>A <see cref="CursorOptions{TSource}"/> configured from the current builder state.</returns>
	public CursorOptions<TSource> ToCursorOptions() => Build();

	/// <summary>
	/// Implicitly converts the builder to a <see cref="CursorOptions{TSource}"/> instance by calling <see cref="Build"/>.
	/// </summary>
	public static implicit operator CursorOptions<TSource>(CursorOptionsBuilder<TSource, TCursor> builder) => builder.Build();
}
