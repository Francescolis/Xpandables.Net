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
using System.Numerics;
using System.Runtime.CompilerServices;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides windowing and analytical extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These operators have no <see cref="AsyncEnumerable"/> equivalent. Each one validates its arguments when it is
/// called, runs when the result is enumerated, and returns a sequence that disposes the source when it is disposed.
/// </remarks>
public static class WindowingExtensions
{
	#region Window

	/// <summary>
	/// Returns a sliding window of elements from the source sequence with the specified window size.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is an array representing a window of consecutive elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Only full windows are returned: a source of n elements yields n - windowSize + 1 windows, none when n is
	/// less than <paramref name="windowSize"/>. Unlike <c>Chunk</c>, consecutive windows overlap.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource[]> Window<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		async IAsyncEnumerable<TSource[]> Iterator([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();

			var window = new Queue<TSource>(InitialCapacity(windowSize));
			await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				if (window.Count == windowSize)
				{
					window.Dequeue();
				}

				window.Enqueue(item);

				if (window.Count == windowSize)
				{
					yield return [.. window];
				}
			}
		}

		return PagedOperators.Wrap(source, Iterator());
	}

	#endregion

	#region WindowedSum / WindowedAverage

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum is accumulated in a wider type: only a window whose sum does not fit in the result type throws
	/// <see cref="OverflowException"/> during enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<int> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, int> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, IntegerWindowedSumIterator<TSource, int, long>(source, windowSize, (item, _) => new ValueTask<int>(selector(item))));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector for <see cref="long"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum is accumulated in a wider type: only a window whose sum does not fit in the result type throws
	/// <see cref="OverflowException"/> during enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<long> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, long> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, IntegerWindowedSumIterator<TSource, long, Int128>(source, windowSize, (item, _) => new ValueTask<long>(selector(item))));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and value selector for <see cref="double"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum slides: each step subtracts the leaving value and adds the entering one, so floating-point
	/// rounding errors accumulate over long sequences instead of being recomputed per window. A non-finite value
	/// (<see cref="double.NaN"/>, an infinity) only affects the windows that contain it.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, double> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, DoubleWindowedSumIterator(source, windowSize, (item, _) => new ValueTask<double>(selector(item)), average: false));
	}

	/// <summary>
	/// Computes a windowed average over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a numeric value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the average of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The average is the sliding sum divided by <paramref name="windowSize"/>; the sliding sum accumulates
	/// floating-point rounding errors over long sequences. A non-finite value (<see cref="double.NaN"/>, an infinity)
	/// only affects the windows that contain it.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedAverage<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, double> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, DoubleWindowedSumIterator(source, windowSize, (item, _) => new ValueTask<double>(selector(item)), average: true));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum is accumulated in a wider type: only a window whose sum does not fit in the result type throws
	/// <see cref="OverflowException"/> during enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<int> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<int>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, IntegerWindowedSumIterator<TSource, int, long>(source, windowSize, selector));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector for <see cref="long"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum is accumulated in a wider type: only a window whose sum does not fit in the result type throws
	/// <see cref="OverflowException"/> during enumeration, like <c>Enumerable.Sum</c>.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<long> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<long>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, IntegerWindowedSumIterator<TSource, long, Int128>(source, windowSize, selector));
	}

	/// <summary>
	/// Computes a windowed sum over the sequence using the specified window size and a cancellation-aware asynchronous value selector for <see cref="double"/> values.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the sum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The sum slides: each step subtracts the leaving value and adds the entering one, so floating-point
	/// rounding errors accumulate over long sequences instead of being recomputed per window. A non-finite value
	/// (<see cref="double.NaN"/>, an infinity) only affects the windows that contain it.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedSum<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<double>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, DoubleWindowedSumIterator(source, windowSize, selector, average: false));
	}

	/// <summary>
	/// Computes a windowed average over the sequence using the specified window size and a cancellation-aware asynchronous value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements of the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a numeric value from each element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the average of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The average is the sliding sum divided by <paramref name="windowSize"/>; the sliding sum accumulates
	/// floating-point rounding errors over long sequences. A non-finite value (<see cref="double.NaN"/>, an infinity)
	/// only affects the windows that contain it.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<double> WindowedAverage<TSource>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<double>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, DoubleWindowedSumIterator(source, windowSize, selector, average: true));
	}

	// The initial capacity of a window's buffer: a window grows to windowSize as the items come, so a large windowSize
	// over a short source allocates nothing upfront.
	private static int InitialCapacity(int windowSize) => Math.Min(windowSize, 16);

	// TAccumulator is wide enough for any window of TValue (long for int, Int128 for long: at most int.MaxValue values),
	// so the running sum never overflows; a window sum that does not fit in TValue throws when it is produced.
	private static async IAsyncEnumerable<TValue> IntegerWindowedSumIterator<TSource, TValue, TAccumulator>(
		IAsyncPagedEnumerable<TSource> source,
		int windowSize,
		Func<TSource, CancellationToken, ValueTask<TValue>> selector,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
		where TValue : IBinaryInteger<TValue>
		where TAccumulator : IBinaryInteger<TAccumulator>
	{
		cancellationToken.ThrowIfCancellationRequested();

		var window = new Queue<TValue>(InitialCapacity(windowSize));
		TAccumulator sum = TAccumulator.Zero;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			TValue value = await selector(item, cancellationToken).ConfigureAwait(false);

			if (window.Count == windowSize)
			{
				sum -= TAccumulator.CreateTruncating(window.Dequeue());
			}

			window.Enqueue(value);
			sum += TAccumulator.CreateTruncating(value);

			if (window.Count == windowSize)
			{
				yield return TValue.CreateChecked(sum);
			}
		}
	}

	// The running sum holds the finite values only; the non-finite ones are counted, so one leaving the window no longer
	// poisons the sum. A running sum that overflows to an infinity is recomputed from the window until it fits again.
	private static async IAsyncEnumerable<double> DoubleWindowedSumIterator<TSource>(
		IAsyncPagedEnumerable<TSource> source,
		int windowSize,
		Func<TSource, CancellationToken, ValueTask<double>> selector,
		bool average,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		var window = new Queue<double>(InitialCapacity(windowSize));
		double finiteSum = 0d;
		int nanCount = 0;
		int positiveInfinityCount = 0;
		int negativeInfinityCount = 0;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			double value = await selector(item, cancellationToken).ConfigureAwait(false);

			if (window.Count == windowSize)
			{
				double leaving = window.Dequeue();
				if (double.IsFinite(leaving))
				{
					finiteSum -= leaving;
				}
				else
				{
					Count(leaving, -1, ref nanCount, ref positiveInfinityCount, ref negativeInfinityCount);
				}
			}

			window.Enqueue(value);
			if (double.IsFinite(value))
			{
				finiteSum += value;
			}
			else
			{
				Count(value, 1, ref nanCount, ref positiveInfinityCount, ref negativeInfinityCount);
			}

			if (!double.IsFinite(finiteSum))
			{
				finiteSum = 0d;
				foreach (double inWindow in window)
				{
					if (double.IsFinite(inWindow))
					{
						finiteSum += inWindow;
					}
				}
			}

			if (window.Count == windowSize)
			{
				double sum = finiteSum;
				if (nanCount > 0)
				{
					sum = double.NaN;
				}
				else
				{
					if (positiveInfinityCount > 0)
					{
						sum += double.PositiveInfinity;
					}

					if (negativeInfinityCount > 0)
					{
						sum += double.NegativeInfinity;
					}
				}

				yield return average ? sum / windowSize : sum;
			}
		}

		static void Count(double value, int delta, ref int nanCount, ref int positiveInfinityCount, ref int negativeInfinityCount)
		{
			if (double.IsNaN(value))
			{
				nanCount += delta;
			}
			else if (double.IsPositiveInfinity(value))
			{
				positiveInfinityCount += delta;
			}
			else
			{
				negativeInfinityCount += delta;
			}
		}
	}

	#endregion

	#region WindowedMin / WindowedMax

	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Same as the overload taking an <see cref="IComparer{T}"/>, called with <see langword="null"/>: values are
	/// compared with <see cref="Comparer{T}.Default"/>, which orders <see langword="null"/> before any other value.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector)
		where TValue : IComparable<TValue> =>
		source.WindowedMin(windowSize, selector, comparer: null);

	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size, value selector and comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer that starts small and doubles, up to
	/// <paramref name="windowSize"/> slots. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(
			source, windowSize, (item, _) => new ValueTask<TValue>(selector(item)), comparer ?? Comparer<TValue>.Default, maximum: false));
	}

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size and value selector.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Same as the overload taking an <see cref="IComparer{T}"/>, called with <see langword="null"/>: values are
	/// compared with <see cref="Comparer{T}.Default"/>, which orders <see langword="null"/> before any other value.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector)
		where TValue : IComparable<TValue> =>
		source.WindowedMax(windowSize, selector, comparer: null);

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size, value selector and comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">A function to extract a value from each element.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer that starts small and doubles, up to
	/// <paramref name="windowSize"/> slots. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, TValue> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(
			source, windowSize, (item, _) => new ValueTask<TValue>(selector(item)), comparer ?? Comparer<TValue>.Default, maximum: true));
	}

	/// <summary>
	/// Computes a windowed minimum over the sequence using the specified window size, a cancellation-aware asynchronous value selector and a comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a value from each element; it receives the enumeration's cancellation token.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the minimum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer that starts small and doubles, up to
	/// <paramref name="windowSize"/> slots. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMin<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(source, windowSize, selector, comparer ?? Comparer<TValue>.Default, maximum: false));
	}

	/// <summary>
	/// Computes a windowed maximum over the sequence using the specified window size, a cancellation-aware asynchronous value selector and a comparer.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TValue">The type of the value returned by the selector.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="windowSize">The size of the sliding window.</param>
	/// <param name="selector">An asynchronous function to extract a value from each element; it receives the enumeration's cancellation token.</param>
	/// <param name="comparer">The comparer for the values; <see langword="null"/> uses <see cref="Comparer{T}.Default"/>.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is the maximum of values in the current window.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="windowSize"/> is less than 1.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>Runs in O(n) time with a monotonic deque held in a ring buffer that starts small and doubles, up to
	/// <paramref name="windowSize"/> slots. Among values the comparer finds equal, the most recent one is returned.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TValue> WindowedMax<TSource, TValue>(this IAsyncPagedEnumerable<TSource> source, int windowSize, Func<TSource, CancellationToken, ValueTask<TValue>> selector, IComparer<TValue>? comparer = null)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

		return PagedOperators.Wrap(source, WindowedExtremumIterator(source, windowSize, selector, comparer ?? Comparer<TValue>.Default, maximum: true));
	}

	private static async IAsyncEnumerable<TValue> WindowedExtremumIterator<TSource, TValue>(
		IAsyncPagedEnumerable<TSource> source,
		int windowSize,
		Func<TSource, CancellationToken, ValueTask<TValue>> selector,
		IComparer<TValue> comparer,
		bool maximum,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		// Monotonic deque in a ring buffer. The live slots are head, head + 1, ... (count of them, modulo
		// the buffer's length), oldest first; their values strictly increase (minimum) or decrease (maximum), so the
		// front holds the extremum of the current window. Every live slot belongs to the current window, so
		// there are at most windowSize of them: both arrays start small and double, up to windowSize slots.
		// The index is a long: an int would overflow (and throw, checked arithmetic) after int.MaxValue items.
		long[] indices = new long[InitialCapacity(windowSize)];
		TValue[] values = new TValue[indices.Length];
		int head = 0;
		int count = 0;
		long index = 0;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			TValue value = await selector(item, cancellationToken).ConfigureAwait(false);

			// The window slides by one element per step, so at most one candidate leaves it.
			if (count > 0 && indices[head] <= index - windowSize)
			{
				head = (head + 1) % indices.Length;
				count--;
			}

			// Drop the candidates the incoming value dominates, ties included: the newest equal value wins.
			while (count > 0)
			{
				int comparison = comparer.Compare(values[(head + count - 1) % indices.Length], value);
				if (maximum ? comparison > 0 : comparison < 0)
				{
					break;
				}

				count--;
			}

			// count is below windowSize here: the buffer is full only when it is shorter than the window.
			if (count == indices.Length)
			{
				int capacity = (int)Math.Min((long)indices.Length * 2, windowSize);
				long[] grownIndices = new long[capacity];
				TValue[] grownValues = new TValue[capacity];
				for (int slot = 0; slot < count; slot++)
				{
					grownIndices[slot] = indices[(head + slot) % indices.Length];
					grownValues[slot] = values[(head + slot) % indices.Length];
				}

				indices = grownIndices;
				values = grownValues;
				head = 0;
			}

			int tail = (head + count) % indices.Length;
			indices[tail] = index;
			values[tail] = value;
			count++;

			if (index >= windowSize - 1)
			{
				yield return values[head];
			}

			index++;
		}
	}

	#endregion

	#region Pairwise

	/// <summary>
	/// Returns a sequence of pairs containing the previous and current elements.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{T}"/> where each element is a tuple containing the previous and current elements.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>A source of n elements yields n - 1 pairs.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<(TSource Previous, TSource Current)> Pairwise<TSource>(this IAsyncPagedEnumerable<TSource> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		return PagedOperators.Wrap(source, PairwiseIterator(
			source, static (previous, current, _) => new ValueTask<(TSource Previous, TSource Current)>((previous, current))));
	}

	/// <summary>
	/// Applies a function to each pair of consecutive elements and returns the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="selector">A function to apply to each pair of consecutive elements (previous, current).</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> where each element is the result of applying the selector to consecutive pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>A source of n elements yields n - 1 results.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> Pairwise<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, TResult> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		return PagedOperators.Wrap(source, PairwiseIterator(
			source, (previous, current, _) => new ValueTask<TResult>(selector(previous, current))));
	}

	/// <summary>
	/// Applies a cancellation-aware asynchronous function to each pair of consecutive elements and returns the results.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TResult">The type of the result elements.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="selector">An asynchronous function to apply to each pair of consecutive elements (previous, current); it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TResult}"/> where each element is the result of applying the selector to consecutive pairs.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or selector is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>A source of n elements yields n - 1 results.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TResult> Pairwise<TSource, TResult>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(selector);

		return PagedOperators.Wrap(source, PairwiseIterator(source, selector));
	}

	private static async IAsyncEnumerable<TResult> PairwiseIterator<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TSource, CancellationToken, ValueTask<TResult>> selector,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		TSource previous = default!;
		bool hasPrevious = false;

		await foreach (TSource current in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			if (hasPrevious)
			{
				yield return await selector(previous, current, cancellationToken).ConfigureAwait(false);
			}

			previous = current;
			hasPrevious = true;
		}
	}

	#endregion

	#region Scan

	/// <summary>
	/// Returns a sequence containing the seed followed by the progressive application of an accumulator function.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <typeparam name="TAccumulate">The type of the accumulator value.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="seed">The initial accumulator value.</param>
	/// <param name="func">An accumulator function to be invoked on each element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TAccumulate}"/> containing the seed, then the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's page size and current page, without a total count or a continuation token: the operator changes the count or the order of the items.</para>
	/// <para>The seed is emitted first, so a source of n elements yields n + 1 values (Rx <c>Scan</c>, by contrast, does not emit the seed).</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TAccumulate> Scan<TSource, TAccumulate>(this IAsyncPagedEnumerable<TSource> source, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		async IAsyncEnumerable<TAccumulate> Iterator([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();

			TAccumulate accumulator = seed;
			yield return accumulator;

			await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				accumulator = func(accumulator, item);
				yield return accumulator;
			}
		}

		return PagedOperators.Wrap(source, Iterator());
	}

	/// <summary>
	/// Returns a sequence containing the progressive application of an accumulator function, starting with the first element.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="func">An accumulator function invoked with the running value and the next element.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged: the operator keeps the source's items one for one, in order.</para>
	/// <para>The first element is emitted as is; a source of n elements yields n values.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Scan<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, TSource> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		return PagedOperators.Project(source, ScanIterator(
			source, (accumulator, item, _) => new ValueTask<TSource>(func(accumulator, item))));
	}

	/// <summary>
	/// Returns a sequence containing the progressive application of a cancellation-aware asynchronous accumulator function, starting with the first element.
	/// </summary>
	/// <typeparam name="TSource">The type of the elements in the source sequence.</typeparam>
	/// <param name="source">The source sequence.</param>
	/// <param name="func">An asynchronous accumulator function invoked with the running value and the next element; it receives the enumeration's cancellation token.</param>
	/// <returns>An <see cref="IAsyncPagedEnumerable{TSource}"/> containing the running accumulator values.</returns>
	/// <exception cref="ArgumentNullException">Thrown when the source sequence or func is null.</exception>
	/// <remarks>
	/// <para>The returned sequence exposes the source's pagination unchanged: the operator keeps the source's items one for one, in order.</para>
	/// <para>The first element is emitted as is; a source of n elements yields n values.</para>
	/// </remarks>
	public static IAsyncPagedEnumerable<TSource> Scan<TSource>(this IAsyncPagedEnumerable<TSource> source, Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentNullException.ThrowIfNull(func);

		return PagedOperators.Project(source, ScanIterator(source, func));
	}

	private static async IAsyncEnumerable<TSource> ScanIterator<TSource>(
		IAsyncPagedEnumerable<TSource> source,
		Func<TSource, TSource, CancellationToken, ValueTask<TSource>> func,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		TSource accumulator = default!;
		bool hasAccumulator = false;

		await foreach (TSource item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			accumulator = hasAccumulator ? await func(accumulator, item, cancellationToken).ConfigureAwait(false) : item;
			hasAccumulator = true;
			yield return accumulator;
		}
	}

	#endregion
}
