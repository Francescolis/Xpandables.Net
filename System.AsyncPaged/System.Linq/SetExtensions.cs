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
using System.ComponentModel;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides set operation and joining extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Append", "Cast", "Concat", "DefaultIfEmpty", "Distinct", "DistinctBy", "Except", "Intersect", "OfType", "Prepend", "Union", "Zip")]
public static partial class SetExtensions
{
	#region Union / Intersect / Except

	/// <summary>
	/// Produces the set union of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">The second sequence whose distinct elements form the union.</param>
	/// <returns>An async paged enumerable that contains the elements from both input sequences, excluding duplicates.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Union(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Union<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Union(other, comparer: null);
	}

	/// <summary>
	/// Produces the set intersection of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">A sequence whose distinct elements that also appear in the first sequence will be returned.</param>
	/// <returns>An async paged enumerable that contains the elements that form the set intersection of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Intersect(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Intersect<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Intersect(other, comparer: null);
	}

	/// <summary>
	/// Produces the set difference of two sequences by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the input sequences.</typeparam>
	/// <param name="source">The first sequence.</param>
	/// <param name="other">A sequence whose elements that also occur in the first sequence will cause those elements to be removed from the returned sequence.</param>
	/// <returns>An async paged enumerable that contains the set difference of the elements of two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the current sequence or the other sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Except(first, second, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Except<TSource>(this IAsyncPagedEnumerable<TSource> source, IAsyncEnumerable<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(other);

		return source.Except(other, comparer: null);
	}

	#endregion

	#region Distinct

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Distinct(source, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Distinct<TSource>(this IAsyncPagedEnumerable<TSource> source) =>
		source.Distinct(comparer: null);

	/// <summary>
	/// Returns distinct elements from the asynchronous paged sequence according to a key selector, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains distinct elements from the source sequence.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>DistinctBy(source, keySelector, comparer: null)</c>, the overload that mirrors <see cref="AsyncEnumerable"/>.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> DistinctBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
		source.DistinctBy(keySelector, comparer: null);

	#endregion
}
