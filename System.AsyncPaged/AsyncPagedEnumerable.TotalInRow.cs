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

namespace System.Collections.Generic;

/// <summary>
/// A row of a page with the count of the query without its page. EF Core inlines that count as a scalar subquery the
/// database computes once (PostgreSQL InitPlan, one SQL Server aggregate): the page and its total come in one command.
/// </summary>
/// <typeparam name="TItem">The type of the page's rows.</typeparam>
/// <remarks>A struct, so a row allocates nothing; built by its constructor in the projection (Expression.New), which trimming
/// keeps, where a member initializer (Expression.Bind of a property accessor) is not trim-safe.</remarks>
internal readonly struct TotalRow<TItem>(TItem item, long total)
{
	public TItem Item { get; } = item;

	public long Total { get; } = total;

	/// <summary>The rows of <paramref name="page"/>, each with the count of <paramref name="counted"/>.</summary>
	public static IQueryable<TotalRow<TItem>> Of(IQueryable<TItem> page, IQueryable<TItem> counted) =>
		page.Select(item => new TotalRow<TItem>(item, counted.LongCount()));
}

public sealed partial class AsyncPagedEnumerable<T>
{
	/// <summary>
	/// An offset page of an asynchronous query (EF Core) read with its total in each row: one command, whenever the
	/// pagination is asked.
	/// </summary>
	/// <remarks>
	/// <para>Asked before the enumeration (as the HTTP result asks it), the pagination opens the page's reader and reads its
	/// first row, whose total it returns; the reader stays open on that row, nothing buffered, and the first enumeration
	/// goes on from it. Disposing the sequence closes a reader no enumeration took. Like any read in progress, it holds the
	/// connection until the sequence is enumerated or disposed.</para>
	/// <para>Asked during an enumeration, the pagination waits for the page's first row instead of sending a count while
	/// the reader holds the connection (Npgsql, or SQL Server without MARS, refuse a second command). A count is sent only
	/// when no read is open: for an empty page beyond the first (an empty first page has a total of 0).</para>
	/// </remarks>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2213:Disposable fields should be disposed",
		Justification = "The gate's lifetime is the sequence's: an enumeration may still release it when the sequence is " +
			"disposed. SemaphoreSlim allocates no unmanaged resource unless AvailableWaitHandle is read, which it is not, " +
			"so collection is sufficient.")]
	private sealed class TotalInRowPage : IAsyncEnumerable<T>, IAsyncDisposable
	{
		// The total before it is read or counted; a count may leave it unknown (Unknown).
		private const long Unread = -1;
		private const long Unknown = -2;

		private readonly IQueryable<T> _counted;
		private readonly IQueryable<T> _page;
		private readonly IQueryable<TotalRow<T>> _pageWithTotal;
		private readonly int? _skip;
		private readonly int? _take;
		private readonly PaginationOptions _options;
		private readonly Func<IQueryable<T>, CancellationToken, ValueTask<long?>> _count;

		// Keeps a count apart from an open page and the page's start apart from an enumeration; never held across an
		// enumeration, so a consumer that asks for the pagination mid-stream cannot deadlock against its own loop.
		private readonly SemaphoreSlim _gate = new(1, 1);

		// The settlements of the enumerations started and not ended, newest last (guarded by the gate).
		private readonly List<TaskCompletionSource> _openSettlements = [];
		private TaskCompletionSource _totalSettled = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private long _total = Unread;

		// The page whose reader the pagination opened, taken by the first enumeration or closed by the disposal.
		private StartedRows? _started;

		private TotalInRowPage(
			IQueryable<T> counted,
			IQueryable<T> page,
			int? skip,
			int? take,
			PaginationOptions options,
			Func<IQueryable<T>, CancellationToken, ValueTask<long?>> count)
		{
			_counted = counted;
			_page = page;
			_pageWithTotal = TotalRow<T>.Of(page, counted);
			_skip = skip;
			_take = take;
			_options = options;
			_count = count;
		}

		/// <summary>The page of <paramref name="query"/>, or null when a count of its page is not a constant (its offset
		/// is unknown): the query is then enumerated as written and counted apart.</summary>
		public static TotalInRowPage? TryCreate(
			IQueryable<T> query,
			PaginationOptions options,
			Func<IQueryable<T>, CancellationToken, ValueTask<long?>> count)
		{
			(IQueryable<T> normalized, int? skip, int? take, bool readable) = QueryPaginationNormalizer.NormalizePage(query);
			if (!readable)
			{
				return null;
			}

			IQueryable<T> page = skip is { } offset ? normalized.Skip(offset) : normalized;
			if (take is { } size)
			{
				page = page.Take(size);
			}

			return new TotalInRowPage(normalized, page, skip, take, options, count);
		}

		public async ValueTask<Pagination> GetPaginationAsync(CancellationToken cancellationToken)
		{
			while (true)
			{
				Task? settled = null;
				await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
				try
				{
					// Before enumeration nothing is read: start the page (its first row has the total). While a page is read,
					// its first row has the total: wait for it. A count is sent only when no read is open.
					if (_openSettlements.Count == 0)
					{
						if (Volatile.Read(ref _started) is null && Interlocked.Read(ref _total) == Unread)
						{
							await StartAsync(cancellationToken).ConfigureAwait(false);
						}

						await EnsureTotalAsync(cancellationToken).ConfigureAwait(false);
					}
					else if (Interlocked.Read(ref _total) == Unread)
					{
						settled = _totalSettled.Task;
					}
				}
				finally
				{
					_ = _gate.Release();
				}

				if (settled is null)
				{
					break;
				}

				// Outside the gate: the page's own loop reads its first row without it. Woken without a total (an enumeration
				// that ended without a row, while another one is open), this waits again for the one still open.
				await settled.WaitAsync(cancellationToken).ConfigureAwait(false);
			}

			long known = Interlocked.Read(ref _total);
			int? totalCount = Total(known >= 0 ? known : null);
			return OffsetPagination(_skip, _take, totalCount, hasNextRow: totalCount is null, _options.Protector);
		}

		public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

		public ValueTask DisposeAsync() =>
			Interlocked.Exchange(ref _started, null) is { } unread ? unread.DisposeAsync() : default;

		private async IAsyncEnumerable<T> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
		{
			// This enumeration's settlement: a later enumeration replaces the shared one, never this one's.
			var settledHere = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

			StartedRows? started;
			bool readsTotal = false;
			await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				// The page the pagination started: this enumeration goes on from its first row, without a command.
				started = Interlocked.Exchange(ref _started, null);
				if (started is null)
				{
					readsTotal = Interlocked.Read(ref _total) == Unread;
					_totalSettled = settledHere;
					_openSettlements.Add(settledHere);
				}
			}
			finally
			{
				_ = _gate.Release();
			}

			if (started is not null)
			{
				await using (started.ConfigureAwait(false))
				{
					using CancellationTokenRegistration registration = cancellationToken.Register(started.Cancel);
					cancellationToken.ThrowIfCancellationRequested();
					if (started.HasRow)
					{
						do
						{
							yield return started.Current;
						}
						while (await started.MoveNextAsync().ConfigureAwait(false));
					}
				}

				yield break;
			}

			try
			{
				await foreach (T row in Rows(readsTotal, settledHere, cancellationToken).ConfigureAwait(false))
				{
					yield return row;
				}
			}
			finally
			{
				await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
				try
				{
					// An enumeration that ends while others are open hands the shared settlement to the newest one still open.
					_ = _openSettlements.Remove(settledHere);
					if (_openSettlements.Count > 0)
					{
						_totalSettled = _openSettlements[^1];
					}

					_ = settledHere.TrySetResult();
				}
				finally
				{
					_ = _gate.Release();
				}
			}

			// The page was read to its end without a row: its total is 0 at the first offset, counted beyond, its reader closed.
			if (Interlocked.Read(ref _total) == Unread)
			{
				await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
				try
				{
					SettleEmptyFirstPage();
					await EnsureTotalAsync(cancellationToken).ConfigureAwait(false);
				}
				finally
				{
					_ = _gate.Release();
				}
			}
		}

		// The rows of the page: with its total, read on the first row (which settles `settled`), or without it.
		private async IAsyncEnumerable<T> Rows(
			bool readsTotal,
			TaskCompletionSource? settled,
			[EnumeratorCancellation] CancellationToken cancellationToken)
		{
			if (!readsTotal)
			{
				await foreach (T row in Asynchronous(_page).WithCancellation(cancellationToken).ConfigureAwait(false))
				{
					yield return row;
				}

				yield break;
			}

			await foreach (TotalRow<T> row in Asynchronous(_pageWithTotal).WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				_ = Interlocked.CompareExchange(ref _total, row.Total, Unread);
				_ = settled?.TrySetResult();
				yield return row.Item;
			}
		}

		private static IAsyncEnumerable<TRow> Asynchronous<TRow>(IQueryable<TRow> query) =>
			query as IAsyncEnumerable<TRow> ?? query.ToAsyncEnumerable();

		// Called under the gate, before any enumeration: reads the page's first row and keeps its reader open on it. An
		// empty page's reader is closed at once and the page kept, so the first enumeration yields nothing without a command.
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Reliability",
			"CA2000:Dispose objects before losing scope",
			Justification = "Disposed when its start fails or finds no row; otherwise owned by _started, which the first " +
				"enumeration or the sequence's disposal disposes.")]
		private async ValueTask StartAsync(CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();

			// The page's reads are cancelled by the pagination's token while the first row is read, then by the enumeration's.
			StartedRows started = new();
			try
			{
				using (cancellationToken.Register(started.Cancel))
				{
					await started.StartAsync(token => Rows(readsTotal: true, settled: null, token)).ConfigureAwait(false);
				}
			}
			catch
			{
				await started.DisposeAsync().ConfigureAwait(false);
				throw;
			}

			Volatile.Write(ref _started, started);
			if (!started.HasRow)
			{
				await started.DisposeAsync().ConfigureAwait(false);
				SettleEmptyFirstPage();
			}
		}

		// No row at the first offset: no row matches, a total of 0 without a count.
		private void SettleEmptyFirstPage()
		{
			if (_skip is null or <= 0)
			{
				_ = Interlocked.CompareExchange(ref _total, 0, Unread);
			}
		}

		private async ValueTask EnsureTotalAsync(CancellationToken cancellationToken)
		{
			if (Interlocked.Read(ref _total) == Unread)
			{
				long? counted = await _count(_counted, cancellationToken).ConfigureAwait(false);
				_ = Interlocked.CompareExchange(ref _total, counted is >= 0 ? counted.Value : Unknown, Unread);
			}
		}
	}

	/// <summary>
	/// A page whose reader the pagination opened to read the total on its first row, positioned on that row: the first
	/// enumeration goes on from it. Disposing it closes the reader; one owner disposes it (the enumeration that took it, or
	/// the sequence's disposal when none did). Its reads are cancelled by <see cref="Cancel"/>.
	/// </summary>
	private sealed class StartedRows : IAsyncDisposable
	{
		private readonly CancellationTokenSource _cancellation = new();
		private IAsyncEnumerator<T>? _rows;

		public bool HasRow { get; private set; }

		public T Current => _rows!.Current;

		public async ValueTask StartAsync(Func<CancellationToken, IAsyncEnumerable<T>> read)
		{
			_rows = read(_cancellation.Token).GetAsyncEnumerator(_cancellation.Token);
			HasRow = await _rows.MoveNextAsync().ConfigureAwait(false);
		}

		public ValueTask<bool> MoveNextAsync() => _rows!.MoveNextAsync();

		public void Cancel()
		{
			try
			{
				_cancellation.Cancel();
			}
			catch (ObjectDisposedException)
			{
				// Disposed: nothing is read any more.
			}
		}

		public async ValueTask DisposeAsync()
		{
			if (_rows is not null)
			{
				await _rows.DisposeAsync().ConfigureAwait(false);
				_rows = null;
			}

			_cancellation.Dispose();
		}
	}
}
