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
using Microsoft.EntityFrameworkCore.Query;

namespace Microsoft.EntityFrameworkCore;

/// <summary>
/// Pages Entity Framework Core queries: the total counts the query without its <c>Skip</c>/<c>Take</c> with
/// <c>LongCountAsync</c>, on the provider, asynchronously and cancelled with the pagination request. A query of another
/// provider (an in-memory <c>AsQueryable()</c>) is counted as <see cref="AsyncPagedEnumerable"/> counts it.
/// </summary>
/// <remarks>With <c>System.Collections.Generic</c> also imported, <c>query.ToAsyncPagedEnumerable()</c>,
/// <c>(strategy)</c>, <c>(cursorOptions)</c>, <c>(cursorOptions, strategy)</c> and <c>(cursorOptions, options)</c> bind to
/// these overloads: every parameter is required, so none needs a default argument. A null cursor with a strategy is passed
/// by name, <c>(cursorOptions: null, strategy)</c>, or as a typed variable: a bare <see langword="null"/> is ambiguous with
/// <c>(paginationFactory, strategy)</c>. A cursor with a strategy is passed by name and the strategy by position,
/// <c>(cursorOptions: cursor, strategy)</c>: naming both is ambiguous with
/// <c>(strategy = Manual, cursorOptions = null)</c> of <c>System.Collections.Generic</c>.</remarks>
public static class AsyncPagedQueryableExtensions
{
	/// <summary>Converts an EF Core query to an <see cref="IAsyncPagedEnumerable{T}"/> whose total is counted asynchronously.</summary>
	/// <typeparam name="TSource">The element type.</typeparam>
	/// <param name="source">The query, with its <c>Skip</c>/<c>Take</c> if it is a page.</param>
	/// <returns>The paged sequence.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source) =>
		ToAsyncPagedEnumerable(source, cursorOptions: null, PaginationStrategy.Manual);

	/// <summary>Converts an EF Core query to an <see cref="IAsyncPagedEnumerable{T}"/> whose total is counted asynchronously.</summary>
	/// <typeparam name="TSource">The element type.</typeparam>
	/// <param name="source">The query, with its <c>Skip</c>/<c>Take</c> if it is a page.</param>
	/// <param name="strategy">The pagination strategy.</param>
	/// <returns>The paged sequence.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source, PaginationStrategy strategy) =>
		ToAsyncPagedEnumerable(source, cursorOptions: null, strategy);

	/// <summary>Converts an EF Core query to an <see cref="IAsyncPagedEnumerable{T}"/> whose total is counted asynchronously.</summary>
	/// <typeparam name="TSource">The element type.</typeparam>
	/// <param name="source">The query, with its <c>Skip</c>/<c>Take</c> if it is a page.</param>
	/// <param name="cursorOptions">The cursor configuration of the continuation token, or <see langword="null"/>.</param>
	/// <returns>The paged sequence.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source, CursorOptions<TSource>? cursorOptions) =>
		ToAsyncPagedEnumerable(source, cursorOptions, PaginationStrategy.Manual);

	/// <summary>Converts an EF Core query to an <see cref="IAsyncPagedEnumerable{T}"/> whose total is counted asynchronously.</summary>
	/// <typeparam name="TSource">The element type.</typeparam>
	/// <param name="source">The query, with its <c>Skip</c>/<c>Take</c> if it is a page.</param>
	/// <param name="cursorOptions">The cursor configuration of the continuation token, or <see langword="null"/>.</param>
	/// <param name="strategy">The pagination strategy.</param>
	/// <returns>The paged sequence.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(
		this IQueryable<TSource> source,
		CursorOptions<TSource>? cursorOptions,
		PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(source);
		return source.Provider is IAsyncQueryProvider
			? AsyncPagedEnumerable.Create(
				source,
				static (query, cancellationToken) => new ValueTask<long>(query.LongCountAsync(cancellationToken)),
				cursorOptions,
				strategy: strategy)
			: AsyncPagedEnumerable.Create(source, cursorOptions, strategy: strategy);
	}

	/// <summary>
	/// Pages an Entity Framework Core query with explicit options: its total counted with <c>LongCountAsync</c>, or left
	/// unknown with <see cref="PaginationOptions.SkipTotal"/>; its continuation token signed with
	/// <see cref="PaginationOptions.Protector"/>.
	/// </summary>
	/// <typeparam name="TSource">The type of the rows.</typeparam>
	/// <param name="source">The query: its <c>Skip</c>/<c>Take</c>, or <c>Take(pageSize)</c> for a keyset page.</param>
	/// <param name="cursorOptions">The keyset cursor of the page, or <see langword="null"/> for an offset page.</param>
	/// <param name="options">Counting and signing.</param>
	/// <returns>The page.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="options"/> is null.</exception>
	public static IAsyncPagedEnumerable<TSource> ToAsyncPagedEnumerable<TSource>(
		this IQueryable<TSource> source,
		CursorOptions<TSource>? cursorOptions,
		PaginationOptions options)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(options);

		return options.SkipTotal || source.Provider is not IAsyncQueryProvider
			? AsyncPagedEnumerable.Create(source, cursorOptions, options)
			: AsyncPagedEnumerable.Create(
				source,
				static (query, cancellationToken) => new ValueTask<long>(query.LongCountAsync(cancellationToken)),
				cursorOptions,
				options);
	}
}
