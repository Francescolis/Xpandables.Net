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
/// Pins the BCL-aligned behaviour and signatures of ExceptBy, IntersectBy and UnionBy on a paged sequence
/// (3.1 #14–19, B12, B21 and B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSetByOperatorTests
{
	[Fact]
	public async Task Aligned_ExceptBy_PullsFirstBeforeEnumeratingSecond()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<string> first = TracedPaged(log, "F", "apple", "banana");
		IAsyncEnumerable<int> second = Traced(log, "S", new[] { 6 });

		Assert.Equal(["apple"], await first.ExceptBy(second, x => x.Length).ToListAsync());
		Assert.Equal(["F.start", "F.next", "S.start"], log.Take(3));
	}

	[Fact]
	public async Task Aligned_ExceptBy_EmptyFirst_NeverStartsSecond()
	{
		List<string> log = [];
		IAsyncPagedEnumerable<string> first = TracedPaged<string>(log, "F");
		IAsyncEnumerable<int> second = Traced(log, "S", new[] { 6 });

		Assert.Empty(await first.ExceptBy(second, x => x.Length).ToListAsync());
		Assert.Empty(await first.ExceptBy(second, (string x, CancellationToken _) => ValueTask.FromResult(x.Length)).ToListAsync());
		Assert.DoesNotContain("S.start", log);
	}

	[Fact]
	public void Aligned_SetByOperators_NullArguments_ReportBclParamNames()
	{
		IAsyncPagedEnumerable<string> nullFirst = null!;
		IAsyncPagedEnumerable<string> first = Paged("a");
		IAsyncEnumerable<int> keys = new[] { 1 }.ToAsyncEnumerable();
		IAsyncEnumerable<string> strings = new[] { "b" }.ToAsyncEnumerable();
		Func<string, int> nullKey = null!;

		// Both null: the BCL validates the receiver first.
		Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.ExceptBy(keys, nullKey)).ParamName);
		Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.IntersectBy(keys, nullKey)).ParamName);
		Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.UnionBy(strings, nullKey)).ParamName);

		Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.ExceptBy((IAsyncEnumerable<int>)null!, x => x.Length)).ParamName);
		Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.IntersectBy((IAsyncEnumerable<int>)null!, x => x.Length)).ParamName);
		Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.UnionBy(null!, x => x.Length)).ParamName);
	}

	[Fact]
	public async Task Aligned_SetByOperators_BindWithBclParameterNames()
	{
		IAsyncPagedEnumerable<string> first = Paged("apple", "banana");
		IAsyncEnumerable<int> keys = new[] { 6 }.ToAsyncEnumerable();
		IAsyncEnumerable<string> others = new[] { "cherry", "fig" }.ToAsyncEnumerable();

		IAsyncPagedEnumerable<string> except = first.ExceptBy(second: keys, keySelector: x => x.Length);
		IAsyncPagedEnumerable<string> intersect = first.IntersectBy(second: keys, keySelector: x => x.Length);
		IAsyncPagedEnumerable<string> union = first.UnionBy(second: others, keySelector: x => x.Length);
		IAsyncPagedEnumerable<string> staticCall = SetByExtensions.ExceptBy(first: first, second: keys, keySelector: x => x.Length);

		Assert.Equal(["apple"], await except.ToListAsync());
		Assert.Equal(["banana"], await intersect.ToListAsync());
		Assert.Equal(["apple", "banana", "fig"], await union.ToListAsync());
		Assert.Equal(["apple"], await staticCall.ToListAsync());
	}
}
