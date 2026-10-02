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
/// Pins the BCL-aligned behaviour and signatures of SelectMany on a paged sequence (3.1 #37–43, B19 and
/// B21 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedSelectManyOperatorTests
{
	[Fact]
	public async Task Aligned_SelectMany_SelectorReturningNull_ThrowsNullReferenceException()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2);

		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(x => (IEnumerable<int>)null!).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(x => (IAsyncEnumerable<int>)null!).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>(null!)).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x, int i) => (IEnumerable<int>)null!).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x, int i) => (IAsyncEnumerable<int>)null!).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(x => (IAsyncEnumerable<int>)null!, (x, c) => x + c).ToListAsync());

		// Deferred minor AP12: the other shapes.
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x, int i, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>(null!)).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x) => (IEnumerable<int>)null!, (int x, int c) => x + c).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany((int x, int i) => (IEnumerable<int>)null!, (int x, int c) => x + c).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(
				(int x, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>(null!),
				(int x, int c, CancellationToken _) => ValueTask.FromResult(x + c)).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(
				(int x) => (IAsyncEnumerable<int>)null!,
				(int x, int c, CancellationToken _) => ValueTask.FromResult(x + c)).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(
				(int x, int i, CancellationToken _) => ValueTask.FromResult<IEnumerable<int>>(null!),
				(int x, int c, CancellationToken _) => ValueTask.FromResult(x + c)).ToListAsync());
		_ = await Assert.ThrowsAsync<NullReferenceException>(
			async () => await source.SelectMany(
				(int x, int i) => (IAsyncEnumerable<int>)null!,
				(int x, int c, CancellationToken _) => ValueTask.FromResult(x + c)).ToListAsync());
	}

	[Fact]
	public void Aligned_SelectMany_NullSelector_ReportsBclParamNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2);

		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
			() => source.SelectMany((Func<int, IEnumerable<int>>)null!)).ParamName);
		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
			() => source.SelectMany((Func<int, IAsyncEnumerable<int>>)null!)).ParamName);
		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
			() => source.SelectMany((Func<int, int, IEnumerable<int>>)null!)).ParamName);
		Assert.Equal("collectionSelector", Assert.Throws<ArgumentNullException>(
			() => source.SelectMany((Func<int, IAsyncEnumerable<int>>)null!, (int x, int c) => x + c)).ParamName);
	}

	[Fact]
	public async Task Aligned_SelectMany_BindsWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2);

		IAsyncPagedEnumerable<int> flat = source.SelectMany(selector: (int x) => new[] { x, x });
		IAsyncPagedEnumerable<int> flatAsync = source.SelectMany(selector: (int x) => new[] { x }.ToAsyncEnumerable());
		IAsyncPagedEnumerable<int> projected = source.SelectMany(
			collectionSelector: (int x) => new[] { x }.ToAsyncEnumerable(),
			resultSelector: (int x, int c) => x + c);

		Assert.Equal([1, 1, 2, 2], await flat.ToListAsync());
		Assert.Equal([1, 2], await flatAsync.ToListAsync());
		Assert.Equal([2, 4], await projected.ToListAsync());
	}
}
