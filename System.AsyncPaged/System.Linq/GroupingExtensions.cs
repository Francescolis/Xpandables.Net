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
using System.Collections;
using System.Runtime.CompilerServices;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides grouping extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
[OwnsPagedOperators("GroupBy")]
public static partial class GroupingExtensions
{
	#region GroupBy

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TSource}"/> object containing a sequence of objects and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector)
		where TKey : notnull
	{
		return source.GroupBy(keySelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and compares the keys by using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TSource}"/> object containing a sequence of objects and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<IGrouping<TKey, TSource>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested(); // Check cancellation before starting

			var groups = new Dictionary<TKey, List<TSource>>(comparer);

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = keySelector(item)
					?? throw new InvalidOperationException($"Key selector returned null for element of type '{typeof(TSource).Name}'.");
				if (!groups.TryGetValue(key, out List<TSource>? group))
				{
					group = [];
					groups[key] = group;
				}
				group.Add(item);
			}

			foreach (KeyValuePair<TKey, List<TSource>> kvp in groups)
			{
				ct.ThrowIfCancellationRequested();
				yield return new Grouping<TKey, TSource>(kvp.Key, kvp.Value);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and projects the elements for each group by using a specified function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the elements in the <see cref="IGrouping{TKey, TElement}"/>.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="elementSelector">A function to map each source element to an element in the <see cref="IGrouping{TKey, TElement}"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TElement}"/> object containing a collection of objects of type <typeparamref name="TElement"/> and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or element selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector)
		where TKey : notnull
	{
		return source.GroupBy(keySelector, elementSelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a key selector function. The keys are compared by using a comparer and each group's elements are projected by using a specified function.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the elements in the <see cref="IGrouping{TKey, TElement}"/>.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="elementSelector">A function to map each source element to an element in the <see cref="IGrouping{TKey, TElement}"/>.</param>
	/// <param name="comparer">An equality comparer to compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an <see cref="IGrouping{TKey, TElement}"/> object containing a collection of objects of type <typeparamref name="TElement"/> and a key.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or element selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector,
		IEqualityComparer<TKey>? comparer)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(elementSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<IGrouping<TKey, TElement>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested(); // Check cancellation before starting

			var groups = new Dictionary<TKey, List<TElement>>(comparer);

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = keySelector(item)
					?? throw new InvalidOperationException($"Key selector returned null for element of type '{typeof(TSource).Name}'.");
				TElement? element = elementSelector(item);
				if (!groups.TryGetValue(key, out List<TElement>? group))
				{
					group = [];
					groups[key] = group;
				}
				group.Add(element);
			}

			foreach (KeyValuePair<TKey, List<TElement>> kvp in groups)
			{
				ct.ThrowIfCancellationRequested();
				yield return new Grouping<TKey, TElement>(kvp.Key, kvp.Value);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and creates a result value from each group and its key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TResult">The type of the result value returned by the result selector function.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="resultSelector">A function to create a result value from each group.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has a type argument of <typeparamref name="TResult"/> and contains one element for each group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or result selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, IEnumerable<TSource>, TResult> resultSelector)
		where TKey : notnull
	{
		return source.GroupBy(keySelector, resultSelector, EqualityComparer<TKey>.Default);
	}

	/// <summary>
	/// Groups the elements of the asynchronous paged sequence according to a specified key selector function and creates a result value from each group and its key. The keys are compared by using a specified comparer.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="resultSelector">A function to create a result value from each group.</param>
	/// <param name="comparer">An equality comparer to compare keys.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> that has a type argument of <typeparamref name="TResult"/> and contains one element for each group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence, key selector, or result selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TKey, IEnumerable<TSource>, TResult> resultSelector,
		IEqualityComparer<TKey>? comparer)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		comparer ??= EqualityComparer<TKey>.Default;

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested(); // Check cancellation before starting

			var groups = new Dictionary<TKey, List<TSource>>(comparer);

			await foreach (TSource? item in source.WithCancellation(ct).ConfigureAwait(false))
			{
				TKey key = keySelector(item)
					?? throw new InvalidOperationException($"Key selector returned null for element of type '{typeof(TSource).Name}'.");
				if (!groups.TryGetValue(key, out List<TSource>? group))
				{
					group = [];
					groups[key] = group;
				}
				group.Add(item);
			}

			foreach (KeyValuePair<TKey, List<TSource>> kvp in groups)
			{
				ct.ThrowIfCancellationRequested();
				yield return resultSelector(kvp.Key, kvp.Value);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	#endregion

	#region BCL parity: element+result GroupBy and asynchronous selectors

	/// <summary>
	/// Groups the elements by a key, projecting each group's elements and then each group into a result.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the projected group elements.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A function to extract the key for each element.</param>
	/// <param name="elementSelector">A function to map each source element to a group element.</param>
	/// <param name="resultSelector">A function to create a result value from a key and its group elements.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one element per group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or any selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TElement, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TKey> keySelector,
		Func<TSource, TElement> elementSelector,
		Func<TKey, IEnumerable<TElement>, TResult> resultSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(elementSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		return source.GroupBy(
			(element, _) => new ValueTask<TKey>(keySelector(element)),
			(element, _) => new ValueTask<TElement>(elementSelector(element)),
			(key, elements, _) => new ValueTask<TResult>(resultSelector(key, elements)),
			comparer);
	}

	/// <summary>
	/// Groups the elements by an asynchronously computed key.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of groupings.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or key selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		return source.GroupBy(
			keySelector,
			(element, _) => new ValueTask<TSource>(element),
			comparer);
	}

	/// <summary>
	/// Groups the elements by an asynchronously computed key, projecting each group's elements asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the projected group elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="elementSelector">A cancellation-aware asynchronous function to map each source element to a group element.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> of groupings.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<IGrouping<TKey, TElement>> GroupBy<TSource, TKey, TElement>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		Func<TSource, CancellationToken, ValueTask<TElement>> elementSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(elementSelector);

		async IAsyncEnumerable<IGrouping<TKey, TElement>> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			Dictionary<TKey, List<TElement>> groups = await BuildGroupsAsync(source, keySelector, elementSelector, comparer, ct).ConfigureAwait(false);

			foreach (KeyValuePair<TKey, List<TElement>> entry in groups)
			{
				ct.ThrowIfCancellationRequested();
				yield return new Grouping<TKey, TElement>(entry.Key, entry.Value);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Groups the elements by an asynchronously computed key and projects each group into a result asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous function to create a result value from a key and its group.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one element per group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or either selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		Func<TKey, IEnumerable<TSource>, CancellationToken, ValueTask<TResult>> resultSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		return source.GroupBy(
			keySelector,
			(element, _) => new ValueTask<TSource>(element),
			resultSelector,
			comparer);
	}

	/// <summary>
	/// Groups the elements by an asynchronously computed key, projecting group elements and each group into a result asynchronously.
	/// </summary>
	/// <typeparam name="TSource">Source element type.</typeparam>
	/// <typeparam name="TKey">The type of the key returned by the key selector function.</typeparam>
	/// <typeparam name="TElement">The type of the projected group elements.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source asynchronous paged sequence.</param>
	/// <param name="keySelector">A cancellation-aware asynchronous function to extract the key for each element.</param>
	/// <param name="elementSelector">A cancellation-aware asynchronous function to map each source element to a group element.</param>
	/// <param name="resultSelector">A cancellation-aware asynchronous function to create a result value from a key and its group elements.</param>
	/// <param name="comparer">An equality comparer to compare keys, or <see langword="null"/> for the default comparer.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> containing one element per group.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or any selector is null.</exception>
	public static IAsyncPagedEnumerable<TResult> GroupBy<TSource, TKey, TElement, TResult>(this IAsyncPagedEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		Func<TSource, CancellationToken, ValueTask<TElement>> elementSelector,
		Func<TKey, IEnumerable<TElement>, CancellationToken, ValueTask<TResult>> resultSelector,
		IEqualityComparer<TKey>? comparer = null)
		where TKey : notnull
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(keySelector);
		ArgumentNullException.ThrowIfNull(elementSelector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		async IAsyncEnumerable<TResult> Iterator([EnumeratorCancellation] CancellationToken ct = default)
		{
			ct.ThrowIfCancellationRequested();

			Dictionary<TKey, List<TElement>> groups = await BuildGroupsAsync(source, keySelector, elementSelector, comparer, ct).ConfigureAwait(false);

			foreach (KeyValuePair<TKey, List<TElement>> entry in groups)
			{
				ct.ThrowIfCancellationRequested();
				yield return await resultSelector(entry.Key, entry.Value, ct).ConfigureAwait(false);
			}
		}

		return AsyncPagedEnumerable.Create(
			Iterator(),
			ct => new ValueTask<Pagination>(source.GetPaginationAsync(ct)));
	}

	/// <summary>
	/// Buffers the source into key-ordered groups, preserving encounter order within each group.
	/// </summary>
	private static async ValueTask<Dictionary<TKey, List<TElement>>> BuildGroupsAsync<TSource, TKey, TElement>(
		IAsyncEnumerable<TSource> source,
		Func<TSource, CancellationToken, ValueTask<TKey>> keySelector,
		Func<TSource, CancellationToken, ValueTask<TElement>> elementSelector,
		IEqualityComparer<TKey>? comparer,
		CancellationToken ct)
		where TKey : notnull
	{
		var groups = new Dictionary<TKey, List<TElement>>(comparer);

		await foreach (TSource item in source.WithCancellation(ct).ConfigureAwait(false))
		{
			TKey key = await keySelector(item, ct).ConfigureAwait(false);
			TElement element = await elementSelector(item, ct).ConfigureAwait(false);

			if (!groups.TryGetValue(key, out List<TElement>? bucket))
			{
				bucket = [];
				groups[key] = bucket;
			}

			bucket.Add(element);
		}

		return groups;
	}

	#endregion

	/// <summary>
	/// Represents a collection of objects that have a common key.
	/// </summary>
	private sealed record Grouping<TKey, TElement>(TKey Key, IReadOnlyList<TElement> Elements) : IGrouping<TKey, TElement>
		where TKey : notnull
	{
		public IEnumerator<TElement> GetEnumerator() => Elements.GetEnumerator();

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
