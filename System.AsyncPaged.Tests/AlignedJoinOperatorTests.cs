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
/// Pins the BCL-aligned behaviour and signatures of Join and GroupJoin on a paged sequence (3.1 #28–31,
/// B13, B16, B18 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedJoinOperatorTests
{
	[Fact]
	public async Task Aligned_Join_PullsOuterBeforeEnumeratingInner()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1, 2);
		IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1, 2 });

		Assert.Equal([2, 4], await outer.Join(inner, o => o, i => i, (o, i) => o + i, comparer: null).ToListAsync());
		Assert.Equal(["O.start", "O.next", "I.start"], log.Take(3));
	}

	[Fact]
	public async Task Aligned_Join_EmptyOuter_NeverStartsInner()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged<int>(log, "O");
		IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

		Assert.Empty(await outer.Join(inner, o => o, i => i, (o, i) => o + i, comparer: null).ToListAsync());
		Assert.Empty(await outer.GroupJoin(inner, o => o, i => i, (o, items) => o, comparer: null).ToListAsync());
		Assert.Empty(await outer.Join(
			inner,
			(int o, CancellationToken _) => ValueTask.FromResult(o),
			(int i, CancellationToken _) => ValueTask.FromResult(i),
			(int o, int i, CancellationToken _) => ValueTask.FromResult(o + i)).ToListAsync());
		Assert.DoesNotContain("I.start", log);
	}

	[Fact]
	public async Task Aligned_Join_NullKeys_NeverMatch()
	{
		IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
		IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

		List<string> joined = await outer.Join(inner, o => o, i => i, (o, i) => $"{o}-{i}", comparer: null).ToListAsync();
		List<string> joinedAsync = await outer.Join(
			inner,
			(string? o, CancellationToken _) => ValueTask.FromResult(o),
			(string? i, CancellationToken _) => ValueTask.FromResult(i),
			(string? o, string? i, CancellationToken _) => ValueTask.FromResult($"{o}-{i}")).ToListAsync();

		Assert.Equal(["a-a"], joined);
		Assert.Equal(["a-a"], joinedAsync);
	}

	[Fact]
	public async Task Aligned_GroupJoin_NullOuterKey_GetsAnEmptyGroup()
	{
		IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
		IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

		List<int> counts = await outer.GroupJoin(inner, o => o, i => i, (o, items) => items.Count(), comparer: null).ToListAsync();

		Assert.Equal([1, 0], counts);
	}

	[Fact]
	public async Task Aligned_GroupJoin_ResultSelector_ReceivesAReadOnlyCollection()
	{
		IAsyncPagedEnumerable<int> outer = Paged(1);
		IAsyncEnumerable<int> inner = new[] { 1, 1 }.ToAsyncEnumerable();
		IEnumerable<int>? received = null;

		_ = await outer.GroupJoin(inner, o => o, i => i, (o, items) => received = items, comparer: null).ToListAsync();

		Assert.Equal([1, 1], received);
		_ = Assert.Throws<NotSupportedException>(() => ((ICollection<int>)received!).Add(2));
	}

	[Fact]
	public void Aligned_Join_NullOuter_ReportsParamNameOuter()
	{
		IAsyncPagedEnumerable<int> outer = null!;
		IAsyncEnumerable<int> inner = new[] { 1 }.ToAsyncEnumerable();

		Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
			() => outer.Join(inner, o => o, i => i, (o, i) => o, comparer: null)).ParamName);
		Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
			() => outer.GroupJoin(inner, o => o, i => i, (o, items) => o, comparer: null)).ParamName);
	}

	[Fact]
	public async Task Aligned_Join_BindsWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> outer = Paged(1, 2);
		IAsyncEnumerable<int> inner = new[] { 2 }.ToAsyncEnumerable();

		IAsyncPagedEnumerable<int> joined = JoinExtensions.Join(
			outer: outer,
			inner: inner,
			outerKeySelector: o => o,
			innerKeySelector: i => i,
			resultSelector: (o, i) => o * i,
			comparer: null);
		IAsyncPagedEnumerable<int> groupJoined = JoinExtensions.GroupJoin(
			outer: outer,
			inner: inner,
			outerKeySelector: o => o,
			innerKeySelector: i => i,
			resultSelector: (o, items) => items.Count(),
			comparer: null);

		Assert.Equal([4], await joined.ToListAsync());
		Assert.Equal([0, 1], await groupJoined.ToListAsync());
	}
}
