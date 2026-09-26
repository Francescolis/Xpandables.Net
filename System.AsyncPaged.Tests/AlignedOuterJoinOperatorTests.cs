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
/// Pins the BCL-aligned behaviour and signatures of LeftJoin and RightJoin on a paged sequence (3.1 #32–35,
/// B13, B14, B16 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedOuterJoinOperatorTests
{
	[Fact]
	public async Task Aligned_LeftJoin_PullsOuterBeforeEnumeratingInner()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1, 2);
		IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

		Assert.Equal(["1-1", "2-0"], await outer.LeftJoin(inner, o => o, i => i, (o, i) => $"{o}-{i}").ToListAsync());
		Assert.Equal(["O.start", "O.next", "I.start"], log.Take(3));
	}

	[Fact]
	public async Task Aligned_LeftJoin_EmptyOuter_NeverStartsInner()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged<int>(log, "O");
		IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1 });

		Assert.Empty(await outer.LeftJoin(inner, o => o, i => i, (o, i) => o).ToListAsync());
		Assert.DoesNotContain("I.start", log);
	}

	[Fact]
	public async Task Aligned_RightJoin_PullsInnerBeforeEnumeratingOuter()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1);
		IAsyncEnumerable<int> inner = Traced(log, "I", new[] { 1, 2 });

		Assert.Equal(["1-1", "0-2"], await outer.RightJoin(inner, o => o, i => i, (o, i) => $"{o}-{i}").ToListAsync());
		Assert.Equal(["I.start", "I.next", "O.start"], log.Take(3));
	}

	[Fact]
	public async Task Aligned_RightJoin_EmptyInner_NeverStartsOuter()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<int> outer = TracedPaged(log, "O", 1);
		IAsyncEnumerable<int> inner = Traced(log, "I", Array.Empty<int>());

		Assert.Empty(await outer.RightJoin(inner, o => o, i => i, (o, i) => i).ToListAsync());
		Assert.DoesNotContain("O.start", log);
	}

	[Fact]
	public async Task Aligned_OuterJoins_NullKeys_NeverMatch()
	{
		IAsyncPagedEnumerable<string?> outer = Paged<string?>("a", null);
		IAsyncEnumerable<string?> inner = new[] { "a", null }.ToAsyncEnumerable();

		List<string> left = await outer.LeftJoin(inner, o => o, i => i, (o, i) => $"{o ?? "_"}-{i ?? "_"}").ToListAsync();
		List<string> right = await outer.RightJoin(inner, o => o, i => i, (o, i) => $"{o ?? "_"}-{i ?? "_"}").ToListAsync();

		Assert.Equal(["a-a", "_-_"], left);
		Assert.Equal(["a-a", "_-_"], right);
	}

	[Fact]
	public void Aligned_OuterJoins_NullOuter_ReportsParamNameOuter()
	{
		IAsyncPagedEnumerable<int> outer = null!;
		IAsyncEnumerable<int> inner = new[] { 1 }.ToAsyncEnumerable();

		Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
			() => outer.LeftJoin(inner, o => o, i => i, (o, i) => o)).ParamName);
		Assert.Equal("outer", Assert.Throws<ArgumentNullException>(
			() => outer.RightJoin(inner, o => o, i => i, (o, i) => i)).ParamName);
	}

	[Fact]
	public async Task Aligned_OuterJoins_BindWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> outer = Paged(1, 2);
		IAsyncEnumerable<int> inner = new[] { 2 }.ToAsyncEnumerable();

		IAsyncPagedEnumerable<int> left = OuterJoinExtensions.LeftJoin(
			outer: outer,
			inner: inner,
			outerKeySelector: o => o,
			innerKeySelector: i => i,
			resultSelector: (o, i) => o * i,
			comparer: null);
		IAsyncPagedEnumerable<int> right = OuterJoinExtensions.RightJoin(
			outer: outer,
			inner: inner,
			outerKeySelector: o => o,
			innerKeySelector: i => i,
			resultSelector: (o, i) => o * i,
			comparer: null);

		Assert.Equal([0, 4], await left.ToListAsync());
		Assert.Equal([4], await right.ToListAsync());
	}
}
