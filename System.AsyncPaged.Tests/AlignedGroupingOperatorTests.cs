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
/// Pins the BCL-aligned behaviour and signatures of GroupBy on a paged sequence (3.1 #20–27, B15, B18 and
/// B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedGroupingOperatorTests
{
	[Fact]
	public async Task Aligned_GroupBy_NullKey_FormsItsOwnGroup()
	{
		IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null, "a");

		List<IGrouping<string?, string?>> groups = await source.GroupBy(s => s, comparer: null).ToListAsync();

		Assert.Equal(2, groups.Count);
		IGrouping<string?, string?> nullGroup = Assert.Single(groups, g => g.Key is null);
		Assert.Equal([null], nullGroup);
	}

	[Fact]
	public async Task Aligned_GroupBy_AsyncNullKey_FormsItsOwnGroup()
	{
		IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null);

		List<IGrouping<string?, string?>> groups = await source
			.GroupBy((string? s, CancellationToken _) => ValueTask.FromResult(s))
			.ToListAsync();

		Assert.Equal(2, groups.Count);
		Assert.Contains(groups, g => g.Key is null);
	}

	[Fact]
	public async Task Aligned_GroupBy_Groupings_AreReadOnlyLists()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		IGrouping<int, int> group = Assert.Single(await source.GroupBy(x => 0, comparer: null).ToListAsync());

		_ = Assert.Throws<NotSupportedException>(() => ((IList<int>)group).Add(4));
	}

	[Fact]
	public async Task Aligned_GroupBy_ResultSelector_ReceivesAReadOnlyList()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);
		IEnumerable<int>? received = null;

		_ = await source.GroupBy(x => 0, (key, items) => received = items, comparer: null).ToListAsync();

		_ = Assert.Throws<NotSupportedException>(() => ((ICollection<int>)received!).Add(4));
	}

	[Fact]
	public void Aligned_GroupBy_NullSourceAndKeySelector_ReportsParamNameSource()
	{
		IAsyncPagedEnumerable<int> source = null!;
		Func<int, int> keySelector = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.GroupBy(keySelector, x => x, (key, items) => key)).ParamName);
	}

	[Fact]
	public async Task Aligned_GroupBy_BindsWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		IAsyncPagedEnumerable<string> grouped = source.GroupBy(
			keySelector: x => x % 2,
			elementSelector: x => x * 10,
			resultSelector: (key, items) => $"{key}:{string.Join(",", items)}",
			comparer: null);

		Assert.Equal(["1:10,30", "0:20"], await grouped.ToListAsync());
	}
}
