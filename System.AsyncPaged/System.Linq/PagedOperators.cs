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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Turns the result of an <see cref="AsyncEnumerable"/> operator applied to a paged source back into a paged
/// sequence. Every derived sequence, generated or hand-written, is built here.
/// </summary>
/// <remarks>
/// <para>The returned sequence owns the source: disposing it disposes the source, as the
/// <see cref="IAsyncPagedEnumerable{T}"/> contract requires of a wrapper. Other sequence arguments of the operator
/// (<c>second</c>, <c>inner</c>, <c>third</c>) are not owned, as in the BCL.</para>
/// <para>A projection (<see cref="Project{TSource, TResult}"/>) keeps the source's pagination: its items are the source's, one for one,
/// in order, so the total and the continuation token still describe them. Any other operator
/// (<see cref="Wrap{TSource, TResult}"/>, <see cref="WrapOrdered{T}"/>) changes the count or the order of the items: its pagination keeps the page size and the
/// current page, without a total or a token, which would describe the source rather than the items yielded.</para>
/// </remarks>
internal static class PagedOperators
{
	/// <summary>
	/// Wraps the result of a projection: the source's pagination unchanged.
	/// </summary>
	internal static IAsyncPagedEnumerable<TResult> Project<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TResult> result)
	{
		if (ReferenceEquals(result, source))
		{
			return (IAsyncPagedEnumerable<TResult>)(object)source;
		}

		// The source is owned, not the operator's result: disposing a BCL iterator while it runs throws.
		return new AsyncPagedEnumerable<TResult>(
			result,
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)),
			PaginationStrategy.Manual,
			owner: source);
	}

	/// <summary>
	/// Wraps the result of an operator that changes the count or the order of the items: the source's page size and
	/// current page, without a total or a continuation token.
	/// </summary>
	/// <remarks>
	/// When the operator returned its source unchanged (<c>Skip(0)</c>, <c>Skip(-1)</c>, <c>SkipLast(0)</c>), the
	/// source itself is returned, so its identity, its pagination and its strategy survive.
	/// </remarks>
	internal static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TResult> result)
	{
		if (ReferenceEquals(result, source))
		{
			return (IAsyncPagedEnumerable<TResult>)(object)source;
		}

		return new AsyncPagedEnumerable<TResult>(
			result,
			async ct => Reshaped(await source.GetPaginationAsync(ct).ConfigureAwait(false)),
			PaginationStrategy.Manual,
			owner: source);
	}

	/// <summary>
	/// Wraps an ordered <see cref="AsyncEnumerable"/> result as an ordered paged sequence rooted at
	/// <paramref name="source"/>; its pagination is <see cref="Reshaped"/>.
	/// </summary>
	internal static IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
		IAsyncPagedEnumerable<T> source,
		IOrderedAsyncEnumerable<T> ordered) =>
		new OrderedAsyncPagedEnumerable<T>(source, ordered, PaginationStrategy.Manual);

	/// <summary>The pagination of a sequence whose items are not the source's: page size and current page only.</summary>
	internal static Pagination Reshaped(Pagination pagination) =>
		pagination with { TotalCount = null, ContinuationToken = null };
}
