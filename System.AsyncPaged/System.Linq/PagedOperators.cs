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
/// The returned sequence exposes the source's pagination unchanged and owns the source: disposing it disposes the
/// source, as the <see cref="IAsyncPagedEnumerable{T}"/> contract requires of a wrapper. Other sequence arguments
/// of the operator (<c>second</c>, <c>inner</c>, <c>third</c>) are not owned, as in the BCL.
/// </remarks>
internal static class PagedOperators
{
	/// <summary>
	/// Wraps <paramref name="result"/> as a paged sequence that forwards the pagination and the disposal of
	/// <paramref name="source"/>.
	/// </summary>
	/// <remarks>
	/// When the operator returned its source unchanged (<c>Skip(0)</c>, <c>Skip(-1)</c>, <c>SkipLast(0)</c>), the
	/// source itself is returned, so its identity and its pagination strategy survive.
	/// </remarks>
	internal static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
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
	/// Wraps an ordered <see cref="AsyncEnumerable"/> result as an ordered paged sequence rooted at
	/// <paramref name="source"/>.
	/// </summary>
	internal static IOrderedAsyncPagedEnumerable<T> WrapOrdered<T>(
		IAsyncPagedEnumerable<T> source,
		IOrderedAsyncEnumerable<T> ordered) =>
		new OrderedAsyncPagedEnumerable<T>(source, ordered, PaginationStrategy.Manual);
}
