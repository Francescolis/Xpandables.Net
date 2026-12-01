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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Lot 5: the windowing operators against a naive O(n·w) oracle, the comparer-based
/// <c>WindowedMin</c>/<c>WindowedMax</c> (null values, custom comparer, one buffer per enumeration),
/// disposal and pagination forwarding.
/// </summary>
public sealed class WindowingExtensionsTests
{
	private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
		items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	private static int[] RandomValues(Random random, int count) =>
		[.. Enumerable.Range(0, count).Select(_ => random.Next(-50, 50))];

	private static List<T[]> NaiveWindows<T>(T[] items, int size)
	{
		var windows = new List<T[]>();
		for (int end = size; end <= items.Length; end++)
		{
			windows.Add(items[(end - size)..end]);
		}

		return windows;
	}

	#region Oracle

	[Fact]
	public async Task SyncOverloads_MatchTheNaiveOracle()
	{
		var random = new Random(20260925);

		for (int length = 0; length <= 10; length++)
		{
			int[] values = RandomValues(random, length);

			for (int size = 1; size <= length + 1; size++)
			{
				List<int[]> windows = NaiveWindows(values, size);
				IAsyncPagedEnumerable<int> source = Paged(values);

				Assert.Equal(windows, await source.Window(size).ToListAsync());
				Assert.Equal(windows.Select(w => w.Sum()), await source.WindowedSum(size, x => x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Sum(x => (long)x)), await source.WindowedSum(size, x => (long)x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Sum(x => (double)x)), await source.WindowedSum(size, x => (double)x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Sum(x => (double)x) / size), await source.WindowedAverage(size, x => (double)x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Min()), await source.WindowedMin(size, x => x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Max()), await source.WindowedMax(size, x => x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Min()), await source.WindowedMin(size, x => x, Comparer<int>.Default).ToListAsync());
				Assert.Equal(windows.Select(w => w.Max()), await source.WindowedMax(size, x => x, Comparer<int>.Default).ToListAsync());
			}

			List<(int Previous, int Current)> pairs = [.. values.Zip(values.Skip(1))];
			Assert.Equal(pairs, await Paged(values).Pairwise().ToListAsync());
			Assert.Equal(pairs.Select(p => p.Current - p.Previous), await Paged(values).Pairwise((a, b) => b - a).ToListAsync());

			List<int> running = [];
			foreach (int value in values)
			{
				running.Add(running.Count == 0 ? value : running[^1] + value);
			}

			Assert.Equal(running, await Paged(values).Scan((a, b) => a + b).ToListAsync());
			Assert.Equal([100, .. running.Select(r => r + 100)], await Paged(values).Scan(100, (a, b) => a + b).ToListAsync());
		}
	}

	[Fact]
	public async Task WindowedSum_Int32Overflow_Throws()
	{
		IAsyncPagedEnumerable<int> sums = Paged(int.MaxValue, 1).WindowedSum(2, x => x);

		await Assert.ThrowsAsync<OverflowException>(() => sums.ToListAsync().AsTask());
	}

	[Fact] // every window's sum fits: the partial sums that do not are no overflow
	public async Task WindowedSum_IntegerWindowsThatFit_DoNotOverflow()
	{
		Assert.Equal([int.MaxValue - 1, int.MaxValue - 1], await Paged(int.MinValue, int.MaxValue, int.MaxValue, int.MinValue).WindowedSum(3, x => x).ToListAsync());
		Assert.Equal([int.MaxValue - 1], await Paged(int.MaxValue, int.MaxValue, int.MinValue).WindowedSum(3, x => x).ToListAsync());
		Assert.Equal([long.MaxValue - 1, long.MaxValue - 1], await Paged(long.MinValue, long.MaxValue, long.MaxValue, long.MinValue).WindowedSum(3, x => x).ToListAsync());
		Assert.Equal([long.MaxValue - 1], await Paged(long.MaxValue, long.MaxValue, long.MinValue)
			.WindowedSum(3, (x, _) => new ValueTask<long>(x)).ToListAsync());
		await Assert.ThrowsAsync<OverflowException>(() => Paged(long.MaxValue, 1L).WindowedSum(2, x => x).ToListAsync().AsTask());
	}

	[Fact] // a NaN or an infinity only affects the windows that contain it
	public async Task WindowedSum_NonFiniteValue_AffectsOnlyItsWindows()
	{
		IAsyncPagedEnumerable<double> source = Paged(1d, double.NaN, 2d, 3d, double.PositiveInfinity, 4d, 5d, double.NegativeInfinity, double.PositiveInfinity, 6d, 7d);

		Assert.Equal(
			[double.NaN, double.NaN, 5d, double.PositiveInfinity, double.PositiveInfinity, 9d, double.NegativeInfinity, double.NaN, double.PositiveInfinity, 13d],
			await source.WindowedSum(2, x => x).ToListAsync());
		Assert.Equal(
			[double.NaN, double.NaN, 2.5d, double.PositiveInfinity, double.PositiveInfinity, 4.5d, double.NegativeInfinity, double.NaN, double.PositiveInfinity, 6.5d],
			await source.WindowedAverage(2, (x, _) => new ValueTask<double>(x)).ToListAsync());
		Assert.Equal([double.PositiveInfinity, double.MaxValue], await Paged(double.MaxValue, double.MaxValue, 1d).WindowedSum(2, x => x).ToListAsync());
	}

	[Fact] // the extremum's buffer grows past its initial size, up to the window
	public async Task WindowedMinMax_LargeWindows_MatchTheNaiveOracle()
	{
		int[] random = RandomValues(new Random(20261130), 400);
		int[] ascending = [.. Enumerable.Range(0, 400)];
		int[] descending = [.. ascending.Select(x => 399 - x)];

		foreach (int[] values in new[] { random, ascending, descending })
		{
			foreach (int size in new[] { 17, 33, 100, 399, 400 })
			{
				List<int[]> windows = NaiveWindows(values, size);

				Assert.Equal(windows.Select(w => w.Min()), await Paged(values).WindowedMin(size, x => x).ToListAsync());
				Assert.Equal(windows.Select(w => w.Max()), await Paged(values).WindowedMax(size, x => x).ToListAsync());
			}
		}
	}

	#endregion

	#region WindowedMin / WindowedMax comparer

	[Fact]
	public async Task WindowedMinMax_NullValues_UseTheDefaultComparer()
	{
		// The constrained overload compares with the default comparer, never CompareTo on the stored value, so a null
		// value does not throw NullReferenceException. Comparer<string>.Default orders null first.
		IAsyncPagedEnumerable<string?> source = Paged<string?>("b", null, "a");

		Assert.Equal<string?>([null, null], await source.WindowedMin(2, s => s!).ToListAsync());
		Assert.Equal(["b", "a"], await source.WindowedMax(2, s => s!).ToListAsync());
	}

	[Fact]
	public async Task WindowedMinMax_UseTheGivenComparer()
	{
		IComparer<int> reversed = Comparer<int>.Create((left, right) => right.CompareTo(left));
		IAsyncPagedEnumerable<int> source = Paged(5, 1, 4, 2, 8, 3);

		Assert.Equal([5, 4, 4, 8, 8], await source.WindowedMin(2, x => x, reversed).ToListAsync());
		Assert.Equal([1, 1, 2, 2, 3], await source.WindowedMax(2, x => x, reversed).ToListAsync());
	}

	[Fact]
	public async Task WindowedMinMax_AcceptValuesThatAreNotIComparable()
	{
		// Box implements no IComparable<T>: only the comparer overloads accept it.
		IComparer<Box> byValue = Comparer<Box>.Create((left, right) => left.Value.CompareTo(right.Value));
		IAsyncPagedEnumerable<int> source = Paged(3, 1, 2);

		Assert.Equal([new Box(1), new Box(1)], await source.WindowedMin(2, x => new Box(x), byValue).ToListAsync());
		Assert.Equal([new Box(3), new Box(2)], await source.WindowedMax(2, x => new Box(x), byValue).ToListAsync());
	}

	[Fact]
	public void WindowedMinMax_AllocateTheirBufferOncePerEnumeration()
	{
		// A linked-list deque allocates one node per element (about 48 bytes): 18 000 more elements
		// cost about 860 KB. The ring buffer allocates two arrays of at most windowSize slots per enumeration.
		int[] small = RandomValues(new Random(1), 2_000);
		int[] large = RandomValues(new Random(2), 20_000);

		_ = AllocatedWhileEnumerating(Paged(small).WindowedMin(8, x => x));
		_ = AllocatedWhileEnumerating(Paged(small).WindowedMax(8, x => x));

		long minDelta = AllocatedWhileEnumerating(Paged(large).WindowedMin(8, x => x))
			- AllocatedWhileEnumerating(Paged(small).WindowedMin(8, x => x));
		long maxDelta = AllocatedWhileEnumerating(Paged(large).WindowedMax(8, x => x))
			- AllocatedWhileEnumerating(Paged(small).WindowedMax(8, x => x));

		Assert.True(minDelta < 64 * 1024, $"WindowedMin allocated {minDelta} more bytes for 18 000 more elements.");
		Assert.True(maxDelta < 64 * 1024, $"WindowedMax allocated {maxDelta} more bytes for 18 000 more elements.");
	}

	private static long AllocatedWhileEnumerating<T>(IAsyncEnumerable<T> sequence)
	{
		long before = GC.GetAllocatedBytesForCurrentThread();
		IAsyncEnumerator<T> enumerator = sequence.GetAsyncEnumerator();
		try
		{
			while (true)
			{
				// Measuring per thread is only meaningful while nothing leaves the thread.
				ValueTask<bool> move = enumerator.MoveNextAsync();
				Assert.True(move.IsCompleted, "The pipeline must complete synchronously for this measurement.");
				if (!move.Result)
				{
					break;
				}
			}
		}
		finally
		{
			ValueTask dispose = enumerator.DisposeAsync();
			Assert.True(dispose.IsCompleted, "The pipeline must complete synchronously for this measurement.");
			dispose.GetAwaiter().GetResult();
		}

		return GC.GetAllocatedBytesForCurrentThread() - before;
	}

	#endregion

	#region Arguments, disposal, pagination

	[Fact]
	public void Operators_ValidateArgumentsWhenCalled()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		Assert.Throws<ArgumentOutOfRangeException>(() => source.Window(0));
		Assert.Throws<ArgumentOutOfRangeException>(() => source.WindowedMin(0, x => x, Comparer<int>.Default));
		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(() => source.WindowedMax(2, (Func<int, int>)null!, null)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => ((IAsyncPagedEnumerable<int>)null!).Pairwise()).ParamName);
	}

	[Fact] // the window's buffer grows with the items: a window far larger than the source allocates nothing upfront
	public async Task Operators_LargeWindowOverAShortSource_YieldNothing()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		Assert.Empty(await source.Window(int.MaxValue).ToListAsync());
		Assert.Empty(await source.WindowedSum(int.MaxValue, x => x).ToListAsync());
		Assert.Empty(await source.WindowedSum(int.MaxValue, x => (double)x).ToListAsync());
		Assert.Empty(await source.WindowedAverage(int.MaxValue, x => (double)x).ToListAsync());
		Assert.Empty(await source.WindowedMin(int.MaxValue, x => x).ToListAsync());
		Assert.Empty(await source.WindowedMax(int.MaxValue, x => x).ToListAsync());
	}

	[Fact]
	public async Task Operators_DisposeTheirSource()
	{
		Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
		[
			s => s.Window(2),
			s => s.WindowedSum(2, x => x),
			s => s.WindowedSum(2, x => (long)x),
			s => s.WindowedSum(2, x => (double)x),
			s => s.WindowedAverage(2, x => (double)x),
			s => s.WindowedMin(2, x => x),
			s => s.WindowedMax(2, x => x),
			s => s.WindowedMin(2, x => x, Comparer<int>.Default),
			s => s.WindowedMax(2, x => x, Comparer<int>.Default),
			s => s.Pairwise(),
			s => s.Pairwise((a, b) => a + b),
			s => s.Scan(0, (a, b) => a + b),
			s => s.Scan((a, b) => a + b),
		];

		foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
		{
			var source = new DisposalCountingSource(1, 2, 3);

			await apply(source).DisposeAsync();

			Assert.Equal(1, source.DisposeCount);
		}
	}

	[Fact]
	public async Task Operators_DropTheTotal()
	{
		IAsyncPagedEnumerable<int> sums = new[] { 1, 2, 3, 4, 5 }.ToAsyncEnumerable().ToAsyncPagedEnumerable(5).WindowedSum(2, x => x);

		Assert.Equal([3, 5, 7, 9], await sums.ToListAsync());
		Assert.Null((await sums.GetPaginationAsync()).TotalCount);
	}

	private sealed record Box(int Value);

	private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
	{
		private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

		public int DisposeCount { get; private set; }

		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			_inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			_inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

		public ValueTask DisposeAsync()
		{
			DisposeCount++;
			return ValueTask.CompletedTask;
		}
	}

	#endregion
}
