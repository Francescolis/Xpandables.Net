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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Lot 5: the cancellation-aware asynchronous overloads of the windowing operators give the same results as
/// their synchronous forms, receive the enumeration's token and dispose their source.
/// </summary>
public sealed class WindowingAsyncOverloadTests
{
	private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
		items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	[Fact]
	public async Task AsyncOverloads_MatchTheSyncOverloads()
	{
		var random = new Random(20260926);

		for (int length = 0; length <= 10; length++)
		{
			int[] values = [.. Enumerable.Range(0, length).Select(_ => random.Next(-50, 50))];
			IAsyncPagedEnumerable<int> source = Paged(values);

			for (int size = 1; size <= length + 1; size++)
			{
				Assert.Equal(
					await source.WindowedSum(size, x => x).ToListAsync(),
					await source.WindowedSum(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
				Assert.Equal(
					await source.WindowedSum(size, x => (long)x).ToListAsync(),
					await source.WindowedSum(size, (x, _) => ValueTask.FromResult((long)x)).ToListAsync());
				Assert.Equal(
					await source.WindowedSum(size, x => (double)x).ToListAsync(),
					await source.WindowedSum(size, (x, _) => ValueTask.FromResult((double)x)).ToListAsync());
				Assert.Equal(
					await source.WindowedAverage(size, x => (double)x).ToListAsync(),
					await source.WindowedAverage(size, (x, _) => ValueTask.FromResult((double)x)).ToListAsync());
				Assert.Equal(
					await source.WindowedMin(size, x => x).ToListAsync(),
					await source.WindowedMin(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
				Assert.Equal(
					await source.WindowedMax(size, x => x).ToListAsync(),
					await source.WindowedMax(size, (x, _) => ValueTask.FromResult(x)).ToListAsync());
			}

			Assert.Equal(
				await source.Pairwise((a, b) => b - a).ToListAsync(),
				await source.Pairwise((a, b, _) => ValueTask.FromResult(b - a)).ToListAsync());
			Assert.Equal(
				await source.Scan((a, b) => a + b).ToListAsync(),
				await source.Scan((a, b, _) => ValueTask.FromResult(a + b)).ToListAsync());
		}
	}

	[Fact]
	public async Task AsyncMinMax_UseTheGivenComparer()
	{
		IComparer<int> reversed = Comparer<int>.Create((left, right) => right.CompareTo(left));
		IAsyncPagedEnumerable<int> source = Paged(5, 1, 4, 2, 8, 3);

		Assert.Equal([5, 4, 4, 8, 8], await source.WindowedMin(2, (x, _) => ValueTask.FromResult(x), reversed).ToListAsync());
		Assert.Equal([1, 1, 2, 2, 3], await source.WindowedMax(2, (x, _) => ValueTask.FromResult(x), reversed).ToListAsync());
	}

	[Fact]
	public async Task AsyncSelectors_ReceiveTheEnumerationToken()
	{
		await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, x)));
		await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, (long)x)));
		await AssertSeesToken(probe => Paged(1, 2).WindowedSum(1, (x, ct) => probe.Touch(ct, (double)x)));
		await AssertSeesToken(probe => Paged(1, 2).WindowedAverage(1, (x, ct) => probe.Touch(ct, (double)x)));
		await AssertSeesToken(probe => Paged(1, 2).WindowedMin(1, (x, ct) => probe.Touch(ct, x)));
		await AssertSeesToken(probe => Paged(1, 2).WindowedMax(1, (x, ct) => probe.Touch(ct, x)));
		await AssertSeesToken(probe => Paged(1, 2).Pairwise((a, b, ct) => probe.Touch(ct, a + b)));
		await AssertSeesToken(probe => Paged(1, 2).Scan((a, b, ct) => probe.Touch(ct, a + b)));
	}

	[Fact]
	public async Task AsyncOverloads_DisposeTheirSource()
	{
		Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
		[
			s => s.WindowedSum(2, (x, _) => ValueTask.FromResult(x)),
			s => s.WindowedSum(2, (x, _) => ValueTask.FromResult((long)x)),
			s => s.WindowedSum(2, (x, _) => ValueTask.FromResult((double)x)),
			s => s.WindowedAverage(2, (x, _) => ValueTask.FromResult((double)x)),
			s => s.WindowedMin(2, (x, _) => ValueTask.FromResult(x)),
			s => s.WindowedMax(2, (x, _) => ValueTask.FromResult(x)),
			s => s.Pairwise((a, b, _) => ValueTask.FromResult(a + b)),
			s => s.Scan((a, b, _) => ValueTask.FromResult(a + b)),
		];

		foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
		{
			var source = new DisposalCountingSource(1, 2, 3);

			await apply(source).DisposeAsync();

			Assert.Equal(1, source.DisposeCount);
		}
	}

	[Fact]
	public void AsyncOverloads_ValidateArgumentsWhenCalled()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3);

		Assert.Throws<ArgumentOutOfRangeException>(() => source.WindowedSum(0, (x, _) => ValueTask.FromResult(x)));
		Assert.Equal("selector", Assert.Throws<ArgumentNullException>(
			() => source.WindowedMin(2, (Func<int, CancellationToken, ValueTask<int>>)null!)).ParamName);
		Assert.Equal("func", Assert.Throws<ArgumentNullException>(
			() => source.Scan((Func<int, int, CancellationToken, ValueTask<int>>)null!)).ParamName);
	}

	/// <summary>
	/// Enumerates with the probe's token; the probe cancels that token from inside the selector and records
	/// whether the token the selector received observed it (true for the token itself or a token linked to it).
	/// </summary>
	private static async Task AssertSeesToken<T>(Func<TokenProbe, IAsyncPagedEnumerable<T>> build)
	{
		using var probe = new TokenProbe();
		try
		{
			await foreach (T _ in build(probe).WithCancellation(probe.Token))
			{
			}
		}
		catch (OperationCanceledException)
		{
			// Cancelling mid-enumeration may stop it; only what the selector saw matters here.
		}

		Assert.True(probe.Observed, "The selector did not receive the enumeration's cancellation token.");
	}

	private sealed class TokenProbe : IDisposable
	{
		private readonly CancellationTokenSource _source = new();

		public CancellationToken Token => _source.Token;

		public bool Observed { get; private set; }

		public ValueTask<TValue> Touch<TValue>(CancellationToken received, TValue value)
		{
			_source.Cancel();
			Observed |= received.IsCancellationRequested;
			return ValueTask.FromResult(value);
		}

		public void Dispose() => _source.Dispose();
	}

	private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
	{
		private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

		public int DisposeCount { get; private set; }

		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			_inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			_inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

		public ValueTask DisposeAsync()
		{
			DisposeCount++;
			return ValueTask.CompletedTask;
		}
	}
}
