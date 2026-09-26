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
/// Provides pagination and filtering extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("Chunk", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast", "TakeWhile", "Where")]
public static partial class PaginationExtensions
{
	/// <summary>
	/// Filters the elements of the asynchronous paged sequence based on an asynchronous predicate that ignores cancellation.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains elements from the source sequence that satisfy the condition.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>Where((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> Where<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.Where((item, _) => predicate(item));
	}

	/// <summary>
	/// Returns elements from the asynchronous paged sequence as long as an asynchronous condition that ignores cancellation is true.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements that occur before the element at which the test no longer passes.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>TakeWhile((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> TakeWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.TakeWhile((item, _) => predicate(item));
	}

	/// <summary>
	/// Bypasses elements in the asynchronous paged sequence as long as an asynchronous condition that ignores cancellation is true, and then returns the remaining elements.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="predicate">An asynchronous function to test each element for a condition.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> that contains the elements starting at the first element that does not pass the test.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or predicate is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged. It describes the source query, not the items this operator yields.</para>
	/// <para>Kept for binary compatibility and hidden from IntelliSense: prefer the cancellation-aware
	/// <c>SkipWhile((item, cancellationToken) =&gt; …)</c>, to which this overload forwards.</para>
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static IAsyncPagedEnumerable<TSource> SkipWhile<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, ValueTask<bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return source.SkipWhile((item, _) => predicate(item));
	}

}
