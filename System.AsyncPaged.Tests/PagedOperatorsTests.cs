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
using System.Reflection;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers <c>System.Linq.PagedOperators.Wrap</c>, the helper every derived paged sequence is built with: it
/// forwards the source's pagination unchanged, owns (disposes) the source, and returns the source itself when the
/// operator did (<c>Skip(0)</c>).
/// </summary>
/// <remarks>
/// The helper is internal and the library is strong-name signed, so it is reached through reflection.
/// </remarks>
public sealed class PagedOperatorsTests
{
	private static IAsyncPagedEnumerable<TResult> Wrap<TSource, TResult>(
		IAsyncPagedEnumerable<TSource> source,
		IAsyncEnumerable<TResult> result)
	{
		MethodInfo wrap = typeof(AsyncPagedEnumerable).Assembly
			.GetType("System.Linq.PagedOperators", throwOnError: true)!
			.GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static)!
			.MakeGenericMethod(typeof(TSource), typeof(TResult));

		return (IAsyncPagedEnumerable<TResult>)wrap.Invoke(null, [source, result])!;
	}

	[Fact]
	public async Task Wrap_Disposal_DisposesTheSource()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x > 1));

		Assert.Equal([2, 3], await wrapped.ToListAsync());
		Assert.Equal(0, source.DisposeCount);

		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public async Task Wrap_DisposedTwice_DisposesTheSourceOnce()
	{
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		await wrapped.DisposeAsync();
		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public async Task Wrap_Chained_DisposesDownToTheRoot()
	{
		var root = new TrackingPagedSource<int>([1, 2]);
		IAsyncPagedEnumerable<int> first = Wrap(root, AsyncEnumerable.Where(root, x => x > 0));
		IAsyncPagedEnumerable<string> second = Wrap(first, AsyncEnumerable.Select(first, x => x.ToString()));

		await second.DisposeAsync();

		Assert.Equal(1, root.DisposeCount);
	}

	[Fact]
	public async Task Wrap_DoesNotOwnTheOtherSequenceArguments()
	{
		var source = new TrackingPagedSource<int>([1, 2]);
		var second = new TrackingPagedSource<string>(["a", "b"]);
		IAsyncPagedEnumerable<(int First, string Second)> wrapped = Wrap(source, AsyncEnumerable.Zip(source, second));

		Assert.Equal([(1, "a"), (2, "b")], await wrapped.ToListAsync());
		await wrapped.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
		Assert.Equal(0, second.DisposeCount);
	}

	[Fact]
	public void Wrap_SyncDispose_ForwardsToADisposableSource()
	{
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		((IDisposable)wrapped).Dispose();

		Assert.Equal(1, source.SyncDisposeCount);
	}

	[Fact]
	public void Wrap_SyncDispose_StartsTheDisposalOfAnAsyncOnlySource()
	{
		// Every IAsyncPagedEnumerable is IAsyncDisposable, not necessarily IDisposable: a synchronous Dispose of
		// the derived sequence must still release it, by starting its DisposeAsync.
		var tracking = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> source = new AsyncOnlyPagedSource<int>(tracking);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Select(source, x => x));

		((IDisposable)wrapped).Dispose();
		((IDisposable)wrapped).Dispose();

		Assert.Equal(1, tracking.DisposeCount);
		Assert.Equal(0, tracking.SyncDisposeCount);
	}

	[Fact]
	public async Task Wrap_WithStrategyView_StillDisposesTheSource()
	{
		var source = new TrackingPagedSource<int>([1]);
		IAsyncPagedEnumerable<int> view = Wrap(source, AsyncEnumerable.Select(source, x => x))
			.WithStrategy(PaginationStrategy.ItemAware);

		await view.DisposeAsync();

		Assert.Equal(1, source.DisposeCount);
	}

	[Fact]
	public void Wrap_ResultIsTheSource_ReturnsTheSourceItself()
	{
		IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1, 2])
			.WithStrategy(PaginationStrategy.ItemAware);

		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Skip(source, 0));

		Assert.Same(source, wrapped);
	}

	[Fact]
	public async Task Wrap_ForwardsTheSourcePaginationUnchanged()
	{
		var source = new TrackingPagedSource<int>([1, 2, 3]);
		IAsyncPagedEnumerable<int> wrapped = Wrap(source, AsyncEnumerable.Where(source, x => x == 2));

		Pagination pagination = await wrapped.GetPaginationAsync();

		Assert.Equal(3, pagination.TotalCount);
	}

	[Fact]
	public async Task Wrap_UsesTheManualStrategy()
	{
		IAsyncPagedEnumerable<int> source = new TrackingPagedSource<int>([1])
			.WithStrategy(PaginationStrategy.ItemAware);

		await using IAsyncPagedEnumerator<int> enumerator =
			Wrap(source, AsyncEnumerable.Where(source, x => x > 0)).GetAsyncEnumerator();

		Assert.Equal(PaginationStrategy.Manual, enumerator.Strategy);
	}

	// Implements only what the interface requires: asynchronous disposal, no IDisposable.
	private sealed class AsyncOnlyPagedSource<T>(IAsyncPagedEnumerable<T> inner) : IAsyncPagedEnumerable<T>
	{
		public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
			new AsyncOnlyPagedSource<T>(inner.WithStrategy(strategy));

		public ValueTask DisposeAsync() => inner.DisposeAsync();
	}
}
