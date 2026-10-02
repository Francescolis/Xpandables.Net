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
/// Pins the BCL-aligned behaviour and signatures of CountBy, AggregateBy, Index and Shuffle on a paged
/// sequence (3.1 #1–4, #6–7, B17, B21 and B22 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedAggregationOperatorTests
{
	[Fact]
	public async Task Aligned_AggregateBy_NullKey_ThrowsArgumentNullExceptionForKey()
	{
		IAsyncPagedEnumerable<string?> source = Paged<string?>("a", null);

		ArgumentNullException withSeed = await Assert.ThrowsAsync<ArgumentNullException>(
			async () => await source.AggregateBy(s => s!, 0, (count, s) => count + 1).ToListAsync());
		ArgumentNullException withSeedSelector = await Assert.ThrowsAsync<ArgumentNullException>(
			async () => await source.AggregateBy(s => s!, key => 0, (count, s) => count + 1).ToListAsync());

		Assert.Equal("key", withSeed.ParamName);
		Assert.Equal("key", withSeedSelector.ParamName);
	}

	[Fact]
	public void Aligned_AggregationOperators_NullSourceAndKeySelector_ReportParamNameSource()
	{
		IAsyncPagedEnumerable<int> source = null!;
		Func<int, int> keySelector = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.CountBy(keySelector)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.AggregateBy(keySelector, 0, (a, x) => a)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.AggregateBy(keySelector, k => 0, (a, x) => a)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Index()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => source.Shuffle()).ParamName);
	}

	[Fact]
	public async Task Aligned_AggregationOperators_BindWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		IAsyncPagedEnumerable<KeyValuePair<int, int>> counted = source.CountBy(keySelector: x => x % 2, keyComparer: null);
		IAsyncPagedEnumerable<KeyValuePair<int, int>> countedAsync = source.CountBy(
			keySelector: (int x, CancellationToken _) => ValueTask.FromResult(x % 2),
			keyComparer: null);
		IAsyncPagedEnumerable<KeyValuePair<int, int>> summed = source.AggregateBy(
			keySelector: x => x % 2,
			seed: 0,
			func: (sum, x) => sum + x,
			keyComparer: null);
		IAsyncPagedEnumerable<KeyValuePair<int, int>> summedAsync = source.AggregateBy(
			keySelector: (int x, CancellationToken _) => ValueTask.FromResult(x % 2),
			seedSelector: (int key, CancellationToken _) => ValueTask.FromResult(0),
			func: (int sum, int x, CancellationToken _) => ValueTask.FromResult(sum + x),
			keyComparer: null);

		Assert.Equal([new(1, 2), new(0, 1)], await counted.ToListAsync());
		Assert.Equal([new(1, 2), new(0, 1)], await countedAsync.ToListAsync());
		Assert.Equal([new(1, 4), new(0, 2)], await summed.ToListAsync());
		Assert.Equal([new(1, 4), new(0, 2)], await summedAsync.ToListAsync());
	}
}
