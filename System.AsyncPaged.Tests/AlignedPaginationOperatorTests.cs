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
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour of Take, Skip, TakeLast, SkipLast, Take(Range) and Chunk on a paged
/// sequence (B1–B5, B20 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedPaginationOperatorTests
{
	[Fact]
	public async Task Aligned_Take_NegativeCount_IsEmptyAndNeverStartsTheSource()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 1, 2, 3);

		IAsyncPagedEnumerable<int> result = source.Take(-1);

		Assert.Empty(await result.ToListAsync());
		Assert.Empty(log);
	}

	[Fact]
	public void Aligned_Skip_NegativeCount_ReturnsTheSourceItself()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		Assert.Same(source, source.Skip(-1));
	}

	[Fact]
	public async Task Aligned_TakeLast_NegativeCount_IsEmptyAndNeverStartsTheSource()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 1, 2, 3);

		IAsyncPagedEnumerable<int> result = source.TakeLast(-1);

		Assert.Empty(await result.ToListAsync());
		Assert.Empty(log);
	}

	[Fact]
	public void Aligned_SkipLast_NegativeCount_ReturnsTheSourceItself()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		Assert.Same(source, source.SkipLast(-1));
	}

	[Fact]
	public async Task Aligned_Skip_Zero_ReturnsTheSourceAndKeepsItsStrategy()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3).WithStrategy(PaginationStrategy.ItemAware);

		IAsyncPagedEnumerable<int> skipped = source.Skip(0);
		IAsyncPagedEnumerable<int> skippedLast = source.SkipLast(0);

		Assert.Same(source, skipped);
		Assert.Same(source, skippedLast);
		await using IAsyncPagedEnumerator<int> enumerator = skipped.GetAsyncEnumerator();
		Assert.Equal(PaginationStrategy.ItemAware, enumerator.Strategy);
	}

	[Fact]
	public async Task Aligned_DerivedChain_DisposesTheRootSourceOnce()
	{
		// Spec 3.5: a generated operator result owns its paged receiver; disposing the end of a chain reaches the
		// root exactly once, however often it is disposed.
		var source = new TrackingPagedSource<int>([1, 2, 3, 4]);
		IAsyncPagedEnumerable<int> result = source.Skip(1).Take(2);

		Assert.Equal([2, 3], await result.ToListAsync());
		Assert.Equal(0, source.DisposeCount);

		await result.DisposeAsync();
		await result.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public async Task Aligned_TakeRange_FromStart_StopsAtTheEndIndex()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);

		Assert.Equal([1, 2], await source.Take(1..3).ToListAsync());
		Assert.Equal(3, log.Occurrences("S.next"));
	}

	[Fact]
	public async Task Aligned_TakeRange_EndFromEnd_StreamsWithBoundedLookAhead()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);

		await using IAsyncEnumerator<int> enumerator = source.Take(..^1).GetAsyncEnumerator();

		Assert.True(await enumerator.MoveNextAsync());
		Assert.Equal(0, enumerator.Current);
		Assert.Equal(2, log.Occurrences("S.next"));
	}

	[Fact]
	public async Task Aligned_TakeRange_StaticallyEmptyFromEnd_NeverStartsTheSource()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> source = TracedPaged(log, "S", 0, 1, 2, 3, 4);

		Assert.Empty(await source.Take(^0..^0).ToListAsync());
		Assert.Empty(await source.Take(^1..^3).ToListAsync());
		Assert.Empty(log);
	}

	[Fact]
	public void Aligned_PaginationOperators_BindWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		IAsyncPagedEnumerable<int> take = source.Take(count: 2);
		IAsyncPagedEnumerable<int> skip = source.Skip(count: 1);
		IAsyncPagedEnumerable<int> takeLast = source.TakeLast(count: 1);
		IAsyncPagedEnumerable<int> skipLast = source.SkipLast(count: 1);
		IAsyncPagedEnumerable<int> range = source.Take(range: 1..2);
		IAsyncPagedEnumerable<int[]> chunk = source.Chunk(size: 2);

		Assert.All(new object[] { take, skip, takeLast, skipLast, range, chunk }, Assert.NotNull);
	}

	[Fact]
	public void Aligned_PaginationOperators_NullSource_ReportsParamNameSource()
	{
		IAsyncPagedEnumerable<int> source = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Take(1)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Skip(1)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.TakeLast(1)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.SkipLast(1)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Take(1..2)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Chunk(2)).ParamName);
	}
}
