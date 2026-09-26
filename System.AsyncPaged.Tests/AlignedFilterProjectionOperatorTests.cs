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
/// Pins the BCL-aligned signatures of Where, TakeWhile, SkipWhile and Select on a paged sequence
/// (3.1 #36, B21 and B24 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedFilterProjectionOperatorTests
{
	[Fact]
	public void Aligned_Select_AsyncSelector_NullReportsParamNameSelector()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
		Func<int, CancellationToken, ValueTask<int>> selector = null!;

		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(() => source.Select(selector)).ParamName);
	}

	[Fact]
	public async Task Aligned_Where_ResultUsesTheManualStrategy()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3).WithStrategy(PaginationStrategy.ItemAware);

		await using IAsyncPagedEnumerator<int> enumerator = source.Where(x => x > 1).GetAsyncEnumerator();

		Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
	}

	[Fact]
	public void Aligned_FilterAndProjection_NullSource_ReportsParamNameSource()
	{
		IAsyncPagedEnumerable<int> source = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Where(x => x > 0)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.TakeWhile((x, i) => i < 1)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.SkipWhile((int x, CancellationToken _) => ValueTask.FromResult(true))).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Select(x => x)).ParamName);
	}

	[Fact]
	public async Task Aligned_FilterAndProjection_BindWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4);

		IAsyncPagedEnumerable<int> where = source.Where(predicate: (int x, int i, CancellationToken _) => ValueTask.FromResult(i > 0));
		IAsyncPagedEnumerable<int> takeWhile = source.TakeWhile(predicate: (int x, CancellationToken _) => ValueTask.FromResult(x < 3));
		IAsyncPagedEnumerable<int> skipWhile = source.SkipWhile(predicate: (int x, int i) => i < 2);
		IAsyncPagedEnumerable<string> select = source.Select(selector: (int x, CancellationToken _) => ValueTask.FromResult(x.ToString()));
		IAsyncPagedEnumerable<int> selectIndexed = source.Select(selector: (int x, int i, CancellationToken _) => ValueTask.FromResult(x + i));

		Assert.Equal([2, 3, 4], await where.ToListAsync());
		Assert.Equal([1, 2], await takeWhile.ToListAsync());
		Assert.Equal([3, 4], await skipWhile.ToListAsync());
		Assert.Equal(["1", "2", "3", "4"], await select.ToListAsync());
		Assert.Equal([1, 3, 5, 7], await selectIndexed.ToListAsync());
	}
}
