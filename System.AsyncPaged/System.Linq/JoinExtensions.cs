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
/// Provides join extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("GroupJoin", "Join")]
public static partial class JoinExtensions
{
	#region Join

	/// <summary>
	/// Correlates the elements of two sequences based on matching keys, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from two matching elements.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has elements of type <typeparamref name="TResult"/> that are obtained by performing an inner join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>Join(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null)</c>, the overload that
	/// mirrors <see cref="AsyncEnumerable"/>; <see langword="null"/> keys never match.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> Join<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, TInner, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);

		return source.Join(inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null);
	}

	#endregion

	#region GroupJoin

	/// <summary>
	/// Correlates the elements of two sequences based on equality of keys and groups the results, by using the default equality comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TInner">The type of the elements of the second sequence.</typeparam>
	/// <typeparam name="TKey">The type of the keys returned by the key selector functions.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="inner">The sequence to join to the first sequence.</param>
	/// <param name="outerKeySelector">A function to extract the join key from each element of the first sequence.</param>
	/// <param name="innerKeySelector">A function to extract the join key from each element of the second sequence.</param>
	/// <param name="resultSelector">A function to create a result element from an element from the first sequence and a collection of matching elements from the second sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that contains elements of type <typeparamref name="TResult"/> that are obtained by performing a grouped join on two sequences.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any of the parameters is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: it forwards to
	/// <c>GroupJoin(outer, inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null)</c>, the overload
	/// that mirrors <see cref="AsyncEnumerable"/>; a <see langword="null"/> key never matches, so its element gets an empty group.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TResult> GroupJoin<TSource, TInner, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TInner> inner,
		Func<TSource, TKey> outerKeySelector,
		Func<TInner, TKey> innerKeySelector,
		Func<TSource, IEnumerable<TInner>, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(source);

		return source.GroupJoin(inner, outerKeySelector, innerKeySelector, resultSelector, comparer: null);
	}

	#endregion
}
