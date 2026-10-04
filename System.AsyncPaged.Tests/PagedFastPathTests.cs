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
using System.Runtime.CompilerServices;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins what the enumeration fast paths keep: the pagination brought up to date when it is read, a source that
/// answers asynchronously, and a computed pagination handed out as one task.
/// </summary>
public sealed class PagedFastPathTests
{
	[Fact]
	public async Task GetPagination_OfAKnownTotal_IsOneTaskSharedByEveryCall()
	{
		IAsyncPagedEnumerable<int> sut = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable(3);

		Task<Pagination> first = sut.GetPaginationAsync();
		Task<Pagination> second = sut.GetPaginationAsync();

		Assert.Same(first, second);
		Assert.Equal(3, (await first).TotalCount);
	}

	[Fact]
	public async Task ItemAwarePagination_ReadAfterSeveralItems_CountsEveryItemRead()
	{
		IAsyncPagedEnumerable<int> sut = AsyncEnumerable.Range(0, 5)
			.ToAsyncPagedEnumerable(PaginationStrategy.ItemAware);
		await using IAsyncPagedEnumerator<int> enumerator = sut.GetAsyncEnumerator();

		for (int i = 0; i < 3; i++)
		{
			Assert.True(await enumerator.MoveNextAsync());
		}

		Assert.Equal(3, enumerator.Pagination.CurrentPage);
		Assert.Equal(1, enumerator.Pagination.PageSize);

		while (await enumerator.MoveNextAsync())
		{
		}

		Assert.Equal(5, enumerator.Pagination.CurrentPage);
		Assert.Equal(5, enumerator.Pagination.TotalCount);
	}

	[Fact]
	public async Task PageAwarePagination_OverASourceThatAnswersAsynchronously_FollowsTheItemsRead()
	{
		IAsyncPagedEnumerable<int> sut = YieldingRange(5)
			.ToAsyncPagedEnumerable(Pagination.Create(pageSize: 2, currentPage: 1, totalCount: 5))
			.WithStrategy(PaginationStrategy.PageAware);
		_ = await sut.GetPaginationAsync();
		await using IAsyncPagedEnumerator<int> enumerator = sut.GetAsyncEnumerator();

		List<int> items = [];
		while (await enumerator.MoveNextAsync())
		{
			items.Add(enumerator.Current);
			if (items.Count == 3)
			{
				Assert.Equal(2, enumerator.Pagination.CurrentPage);
			}
		}

		Assert.Equal([0, 1, 2, 3, 4], items);
		Assert.Equal(3, enumerator.Pagination.CurrentPage);
	}

	[Fact]
	public async Task GetPagination_WithACancelledToken_IsACancelledTaskCarryingTheOperationCanceledException()
	{
		IAsyncPagedEnumerable<int> sut = AsyncPagedEnumerable.Create(
			AsyncEnumerable.Range(0, 3), _ => ValueTask.FromResult(Pagination.FromTotalCount(3)));
		using CancellationTokenSource cancellation = new();
		cancellation.Cancel();

		Task<Pagination> pagination = sut.GetPaginationAsync(cancellation.Token);

		Assert.True(pagination.IsCanceled);
		_ = await Assert.ThrowsAsync<OperationCanceledException>(() => pagination);
	}

	[Fact]
	public async Task MoveNext_AfterDisposal_ReturnsAFaultedTaskRatherThanThrowing()
	{
		IAsyncPagedEnumerator<int> enumerator = AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable(3).GetAsyncEnumerator();
		await enumerator.DisposeAsync();

		ValueTask<bool> moving = default;
		Assert.Null(Record.Exception(() => moving = enumerator.MoveNextAsync()));
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await moving);
	}

	[Fact]
	public async Task MoveNext_WithACancelledToken_ReturnsACancelledTaskRatherThanThrowing()
	{
		using CancellationTokenSource cancellation = new();
		cancellation.Cancel();
		IAsyncPagedEnumerable<int> factoryBuilt = AsyncPagedEnumerable.Create<int>(
			_ => ValueTask.FromResult(AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable(3)));

		foreach (IAsyncPagedEnumerable<int> sut in new[] { AsyncEnumerable.Range(0, 3).ToAsyncPagedEnumerable(3), factoryBuilt })
		{
			await using IAsyncPagedEnumerator<int> enumerator = sut.GetAsyncEnumerator(cancellation.Token);

			ValueTask<bool> moving = default;
			Assert.Null(Record.Exception(() => moving = enumerator.MoveNextAsync()));
			Task<bool> task = moving.AsTask();
			Assert.True(task.IsCanceled);
			_ = await Assert.ThrowsAsync<OperationCanceledException>(() => task);
		}
	}

	[Fact] // the source's call is not wrapped: a try block on the path of every item costs as much as the enumeration
	public async Task MoveNext_OverASourceThatThrowsSynchronously_LetsTheExceptionThrough()
	{
		await using IAsyncPagedEnumerator<int> enumerator = new ThrowingSource().ToAsyncPagedEnumerable(1).GetAsyncEnumerator();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => _ = enumerator.MoveNextAsync());
		Assert.Equal("synchronous", exception.Message);
	}

	private sealed class ThrowingSource : IAsyncEnumerable<int>, IAsyncEnumerator<int>
	{
		public int Current => 0;

		public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

		public ValueTask<bool> MoveNextAsync() => throw new InvalidOperationException("synchronous");

		public ValueTask DisposeAsync() => default;
	}

	private static async IAsyncEnumerable<int> YieldingRange(int count, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		for (int i = 0; i < count; i++)
		{
			await Task.Yield();
			cancellationToken.ThrowIfCancellationRequested();
			yield return i;
		}
	}
}
