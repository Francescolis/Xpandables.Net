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
/// Pins the BCL-aligned behaviour and signatures of the set operators of <c>SetExtensions</c> on a paged
/// sequence (3.1 #5, #8–13, #44–47, B12 and B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSetOperatorTests
{
    [Fact]
    public async Task Aligned_Except_PullsFirstBeforeEnumeratingSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> first = TracedPaged(log, "F", 1, 2, 3);
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 2 });

        Assert.Equal([1, 3], await first.Except(second, EqualityComparer<int>.Default).ToListAsync());
        Assert.Equal(["F.start", "F.next", "S.start"], log.Take(3));
    }

    [Fact]
    public async Task Aligned_Except_EmptyFirst_NeverStartsSecond()
    {
        List<string> log = [];
        IAsyncPagedEnumerable<int> first = TracedPaged<int>(log, "F");
        IAsyncEnumerable<int> second = Traced(log, "S", new[] { 2 });

        Assert.Empty(await first.Except(second).ToListAsync());
        Assert.DoesNotContain("S.start", log);
    }

    [Fact]
    public void Aligned_SetOperators_NullArguments_ReportBclParamNames()
    {
        IAsyncPagedEnumerable<int> nullFirst = null!;
        IAsyncPagedEnumerable<int> first = Paged(1, 2);
        IAsyncEnumerable<int> second = new[] { 2 }.ToAsyncEnumerable();

        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Concat(second)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Union(second, null)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => nullFirst.Zip(second)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Concat(null!)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Union(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Intersect(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Except(null!, null)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!, (a, b) => a + b)).ParamName);
        Assert.Equal("second", Assert.Throws<ArgumentNullException>(() => first.Zip((IAsyncEnumerable<int>)null!, second)).ParamName);
    }

    [Fact]
    public async Task Aligned_SetOperators_BindWithBclParameterNames()
    {
        IAsyncPagedEnumerable<int> first = Paged(1, 2, 3);
        IAsyncEnumerable<int> second = new[] { 3, 4 }.ToAsyncEnumerable();

        IAsyncPagedEnumerable<int> concat = first.Concat(second: second);
        IAsyncPagedEnumerable<int> union = first.Union(second: second, comparer: null);
        IAsyncPagedEnumerable<int> intersect = first.Intersect(second: second, comparer: null);
        IAsyncPagedEnumerable<int> except = first.Except(second: second, comparer: null);
        IAsyncPagedEnumerable<int> distinct = first.Distinct(comparer: null);
        IAsyncPagedEnumerable<int> distinctBy = first.DistinctBy(keySelector: x => x % 2, comparer: null);
        IAsyncPagedEnumerable<int> defaulted = Paged<int>().DefaultIfEmpty(defaultValue: 7);
        IAsyncPagedEnumerable<(int First, int Second)> zipped = first.Zip(second: second);
        IAsyncPagedEnumerable<int> zippedWith = first.Zip(second: second, resultSelector: (a, b) => a + b);
        IAsyncPagedEnumerable<(int First, int Second, int Third)> zipped3 = first.Zip(second: second, third: second);
        IAsyncPagedEnumerable<int> staticCall = SetExtensions.Concat(first: first, second: second);

        Assert.Equal([1, 2, 3, 3, 4], await concat.ToListAsync());
        Assert.Equal([1, 2, 3, 4], await union.ToListAsync());
        Assert.Equal([3], await intersect.ToListAsync());
        Assert.Equal([1, 2], await except.ToListAsync());
        Assert.Equal([1, 2, 3], await distinct.ToListAsync());
        Assert.Equal([1, 2], await distinctBy.ToListAsync());
        Assert.Equal([7], await defaulted.ToListAsync());
        Assert.Equal([(1, 3), (2, 4)], await zipped.ToListAsync());
        Assert.Equal([4, 6], await zippedWith.ToListAsync());
        Assert.Equal([(1, 3, 3), (2, 4, 4)], await zipped3.ToListAsync());
        Assert.Equal([1, 2, 3, 3, 4], await staticCall.ToListAsync());
    }
}
