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
using System.Runtime.ExceptionServices;

namespace System.Collections.Generic;

/// <summary>
/// Represents an asynchronous, paged enumerable over a sequence with lazy pagination metadata computation.
/// </summary>
/// <remarks>
/// The pagination is computed by the first caller, under the lifetime of the instance, and shared by every caller
/// and by every view returned by <see cref="WithStrategy"/>; a failed or cancelled computation is run again by the
/// next caller. A source created without a pagination factory is streamed: its pagination is
/// <see cref="Pagination.Empty"/> (an unknown total) and nothing is buffered.
/// </remarks>
/// <typeparam name="T">The type of elements in the sequence.</typeparam>
public sealed partial class AsyncPagedEnumerable<T> : IAsyncPagedEnumerable<T>, IAsyncDisposable, IDisposable
{
	private readonly Core _core;
	private readonly PaginationStrategy _strategy;

	// A query of an asynchronous provider counted before its page is read (see the query constructor). Kept here, next to
	// the strategy where the object's alignment leaves room for it, rather than in the core: no sequence grows for it.
	private readonly bool _countsBeforeReading;

	/// <summary>
	/// Initializes a new instance of the <see cref="AsyncPagedEnumerable{T}"/> class with an async enumerable source.
	/// </summary>
	/// <remarks>
	/// This constructor is designed for scenarios where pagination metadata can be provided via a factory function.
	/// The pagination state is computed lazily when <see cref="GetPaginationAsync"/> is called.
	/// </remarks>
	/// <param name="source">The asynchronous enumerable representing the data source. Cannot be <see langword="null"/>.</param>
	/// <param name="paginationFactory">A factory function that creates <see cref="Pagination"/> metadata.
	/// If null, the pagination is <see cref="Pagination.Empty"/>: the total is unknown and the source is streamed.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="owner">An optional sequence this instance owns instead of <paramref name="source"/>. When set,
	/// disposing this instance disposes <paramref name="owner"/> only: <paramref name="source"/> is then an operator's
	/// result built over it, a BCL iterator that throws when disposed while it runs.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IAsyncEnumerable<T> source,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory = default,
		PaginationStrategy strategy = PaginationStrategy.Manual,
		IAsyncDisposable? owner = null)
	{
		ArgumentNullException.ThrowIfNull(source);

		_core = new Core(source, null, paginationFactory, paginationFactory is null ? Pagination.Empty : null, null, owner);
		_strategy = strategy;
	}

	/// <summary>
	/// Initializes a new instance over a source whose pagination is known: nothing is computed, every
	/// <see cref="GetPaginationAsync"/> returns it as one completed task, and every enumerator starts from it.
	/// </summary>
	internal AsyncPagedEnumerable(IAsyncEnumerable<T> source, Pagination pagination, PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(source);

		_core = new Core(source, null, null, pagination, null, null);
		_strategy = strategy;
	}

	/// <summary>
	/// Initializes a new instance over one page of a query: its <c>Skip</c>/<c>Take</c>, or the keyset of
	/// <paramref name="cursorOptions"/>.
	/// </summary>
	/// <param name="query">The queryable data source. Cannot be <see langword="null"/>.</param>
	/// <param name="cursorOptions">The keyset cursor of the page, or <see langword="null"/> for an offset page.</param>
	/// <param name="options">Whether the total is counted and how the continuation token is signed;
	/// <see langword="null"/> for <see cref="PaginationOptions.Default"/>.</param>
	/// <param name="strategy">The pagination strategy to apply.</param>
	/// <param name="totalCountAsync">Counts the query without its page; <see langword="null"/> counts an in-memory query with
	/// <c>LongCount()</c>.</param>
	/// <param name="totalInRow">Whether the query's provider reads the page and its total in one command when each row
	/// carries the count of the query without its page (EF Core inlines that subquery): the page is then read with it, and
	/// <paramref name="totalCountAsync"/> counts only an empty page beyond the first.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> is null.</exception>
	/// <exception cref="InvalidOperationException">The query's provider is not in memory, no asynchronous count is given and
	/// <see cref="PaginationOptions.SkipTotal"/> is not set, or <paramref name="cursorOptions"/> is set and the query has a
	/// <c>Skip</c> or does not end with <c>Take(pageSize)</c>.</exception>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "A page read with its total is owned by the core, which disposes it with the sequence.")]
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		CursorOptions<T>? cursorOptions,
		PaginationOptions? options,
		PaginationStrategy strategy,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync,
		bool totalInRow = false)
	{
		ArgumentNullException.ThrowIfNull(query);

		options ??= PaginationOptions.Default;
		Func<IQueryable<T>, CancellationToken, ValueTask<long?>> count = Counter(query, totalCountAsync, options);
		totalInRow &= !options.SkipTotal;

		// A query of an asynchronous provider holds a connection while its page is read: a pagination asked during the
		// enumeration must not send its count then (Npgsql, SQL Server without MARS refuse a second command). Its total is
		// read in the page's rows, or counted before the page is read.
		bool asynchronous = totalCountAsync is not null && !options.SkipTotal && query.Provider is not EnumerableQuery;
		if (cursorOptions is not null)
		{
			_core = new Core(null, null, null, null, KeysetPageReader(query, cursorOptions, options, count, totalInRow), null);
		}
		else if (options.SkipTotal && OffsetPageReader(query, options) is { } offsetPage)
		{
			_core = new Core(null, null, null, null, offsetPage, null);
		}
		else if (totalInRow && TotalInRowPage.TryCreate(query, options, count) is { } page)
		{
			_core = new Core(page, null, page.GetPaginationAsync, null, null, page);
		}
		else
		{
			_core = new Core(null, query, QueryablePaginationFactory(query, options, count), null, null, null);
			_countsBeforeReading = asynchronous;
		}

		_strategy = strategy;
	}

	/// <summary>
	/// Initializes a new instance over a query enumerated as written, whose pagination a factory provides.
	/// </summary>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="query"/> or <paramref name="paginationFactory"/> is null.</exception>
	internal AsyncPagedEnumerable(
		IQueryable<T> query,
		Func<CancellationToken, ValueTask<Pagination>> paginationFactory,
		PaginationStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(paginationFactory);

		_core = new Core(null, query, paginationFactory, null, null, null);
		_strategy = strategy;
	}

	private AsyncPagedEnumerable(Core core, PaginationStrategy strategy, bool countsBeforeReading)
	{
		_core = core;
		_strategy = strategy;
		_countsBeforeReading = countsBeforeReading;
	}

	/// <inheritdoc/>
	/// <remarks>The returned view shares the source, the computed pagination and the lifetime of this instance:
	/// disposing any of them disposes the shared state once.</remarks>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_strategy == strategy ? this : new AsyncPagedEnumerable<T>(_core, strategy, _countsBeforeReading);

	/// <inheritdoc/>
	/// <exception cref="ObjectDisposedException">This sequence or one of its views has been disposed.</exception>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(_core.IsDisposed, this);

		// One read: the items and the pagination handed to the enumerator come from the same moment. A known
		// pagination is the start; otherwise, if the computation is still pending (or has not started), this
		// enumerator starts with Pagination.Empty; it never later reflects the completed Pagination (the value is
		// copied into it here, not observed live) — only a GetAsyncEnumerator call made after the computation
		// completes sees it.
		Task<State>? state = _core.PublishedState;
		Pagination initial = _core.KnownPagination
			?? (state is { IsCompletedSuccessfully: true } ? state.Result.Pagination : Pagination.Empty);

		IAsyncEnumerator<T> enumerator = _core switch
		{
			// A keyset page, or an offset page whose total is not counted, is read with its pagination, once, and its rows
			// yielded from that read.
			{ ReadsPage: true } => EnumeratePageAsync(_core, cancellationToken).GetAsyncEnumerator(cancellationToken),
			// A query of an asynchronous provider whose total is counted: counted first, then read.
			{ Queryable: { } query } when _countsBeforeReading => CountThenReadAsync(_core, query, cancellationToken).GetAsyncEnumerator(cancellationToken),
			// A query that is asynchronous itself (EF Core) is read asynchronously, with the token.
			{ Queryable: { } query } => (query as IAsyncEnumerable<T> ?? query.ToAsyncEnumerable()).GetAsyncEnumerator(cancellationToken),
			_ => _core.Source!.GetAsyncEnumerator(cancellationToken)
		};

		return AsyncPagedEnumerator.Create(enumerator, initial, _strategy, cancellationToken);
	}

	/// <inheritdoc/>
	/// <exception cref="ObjectDisposedException">This sequence or one of its views has been disposed.</exception>
	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		if (_core.IsDisposed)
		{
			return Task.FromException<Pagination>(new ObjectDisposedException(GetType().FullName));
		}

		// A cached pagination is returned regardless of the token: a caller that only wants an
		// already-computed value should not be denied it by an incidentally
		// cancelled token. Only a caller that would actually start or wait for the computation observes a
		// pre-cancelled token. The computed value is handed out as one task, shared by every later call.
		if (_core.ComputedPagination is { } computed)
		{
			return computed;
		}

		if (cancellationToken.IsCancellationRequested)
		{
			return CanceledAsync(cancellationToken);
		}

		// The shared computation runs under the instance lifetime; each caller observes only its own token. One that
		// completes synchronously is handed out as the shared task.
		Task<State> state = _core.GetStateAsync();
		return state.IsCompletedSuccessfully && _core.ComputedPagination is { } completed
			? completed
			: WaitForPaginationAsync(state, cancellationToken);
	}

	// An async method makes the exception a cancelled task, which rethrows this same OperationCanceledException.
	private static async Task<Pagination> CanceledAsync(CancellationToken cancellationToken)
	{
		await Task.CompletedTask.ConfigureAwait(false);
		cancellationToken.ThrowIfCancellationRequested();
		return default;
	}

	private static async Task<Pagination> WaitForPaginationAsync(Task<State> state, CancellationToken cancellationToken) =>
		(await state.WaitAsync(cancellationToken).ConfigureAwait(false)).Pagination;

	/// <inheritdoc/>
	/// <remarks>Cancels the in-flight pagination computation and releases the source once that computation has
	/// ended. If the computation ignores cancellation, the source is released only once it eventually does. When no
	/// computation is in flight, the release starts inline; its failure is thrown from this call only when the release
	/// completes synchronously, otherwise it is recorded for <see cref="DisposeAsync"/> callers. A call on another view
	/// returned by <see cref="WithStrategy"/> - which shares the same source and computation as this one - shares that
	/// same release instead of starting its own; like this call, it never waits for that release to end.</remarks>
	public void Dispose() => _core.Dispose();

	/// <inheritdoc/>
	/// <remarks>Cancels the in-flight pagination computation, waits for it to end, then releases the source. If
	/// the computation ignores cancellation, the returned <see cref="ValueTask"/> does not complete until it
	/// eventually does. A call on another view returned by <see cref="WithStrategy"/> - which shares the same
	/// source and computation as this one - awaits that same release instead of returning as soon as it finds
	/// disposal already under way. Calling this from inside the pagination computation itself deadlocks: as the
	/// first (winning) call, its own wait for that computation to end waits on the very computation making the
	/// call; as a later call joining another view's already in-flight disposal, that other disposal's own such
	/// wait never ends either, so neither call ever does.</remarks>
	public ValueTask DisposeAsync() => _core.DisposeAsync();

	// The count of the query without its page: nothing when SkipTotal is set, the caller's asynchronous count, or the
	// synchronous LongCount() of an in-memory query. Any other provider would block a thread on I/O: refused here, when
	// the sequence is created, rather than on the first pagination request.
	private static Func<IQueryable<T>, CancellationToken, ValueTask<long?>> Counter(
		IQueryable<T> query,
		Func<IQueryable<T>, CancellationToken, ValueTask<long>>? totalCountAsync,
		PaginationOptions options)
	{
		if (options.SkipTotal)
		{
			return static (_, _) => new ValueTask<long?>((long?)null);
		}

		if (totalCountAsync is not null)
		{
			return async (counted, cancellationToken) => await totalCountAsync(counted, cancellationToken).ConfigureAwait(false);
		}

		if (query.Provider is EnumerableQuery)
		{
			return static (counted, _) => new ValueTask<long?>(counted.LongCount());
		}

		throw new InvalidOperationException(
			$"The query's provider ({query.Provider.GetType().Name}) is not in memory: counting it with LongCount() would block a " +
			"thread. Count it asynchronously (pass totalCountAsync; the ToAsyncPagedEnumerable overloads of Xpandables.EntityFramework " +
			"count with LongCountAsync), or leave the total unknown (PaginationOptions.SkipTotal).");
	}

	// A count beyond int.MaxValue is clamped; a negative count is unknown.
	private static int? Total(long? counted) => counted switch
	{
		null or < 0 => null,
		> int.MaxValue => int.MaxValue,
		{ } value => (int)value
	};

	// The pagination of a query enumerated as written. A total left unknown (a negative count) cannot rule a next page
	// out: the token is offered, as for any page whose size is known. A page whose count is not a constant has no token and
	// an unknown current page (0): its offset is not known.
	private static Func<CancellationToken, ValueTask<Pagination>> QueryablePaginationFactory(
		IQueryable<T> queryable,
		PaginationOptions options,
		Func<IQueryable<T>, CancellationToken, ValueTask<long?>> count)
	{
		(IQueryable<T> normalizedQuery, int? skip, int? take, bool readable) = QueryPaginationNormalizer.NormalizePage(queryable);
		return async cancellationToken =>
		{
			cancellationToken.ThrowIfCancellationRequested();

			int? totalCount = Total(await count(normalizedQuery, cancellationToken).ConfigureAwait(false));
			Pagination pagination = OffsetPagination(skip, take, totalCount, hasNextRow: totalCount is null, options.Protector);
			return readable ? pagination : pagination with { CurrentPage = 0, ContinuationToken = null };
		};
	}

	// An offset page whose total is not counted: Skip(skip).Take(take + 1), read once with the pagination it proves. The
	// extra row says a next page exists and is not yielded. Null without a positive Take, or when a count of the page is
	// not a constant (its offset is unknown): the query is then enumerated as written.
	private static Func<CancellationToken, ValueTask<State>>? OffsetPageReader(IQueryable<T> query, PaginationOptions options)
	{
		(IQueryable<T> normalized, int? skip, int? take, bool readable) = QueryPaginationNormalizer.NormalizePage(query);
		if (take is not > 0 || !readable)
		{
			return null;
		}

		int pageSize = take.Value;
		IQueryable<T> page = (skip is { } offset ? normalized.Skip(offset) : normalized)
			.Take(pageSize == int.MaxValue ? pageSize : pageSize + 1);

		return async cancellationToken =>
		{
			List<T> rows = await ReadPageAsync(page, cancellationToken).ConfigureAwait(false);
			bool hasNextRow = rows.Count > pageSize;
			if (hasNextRow)
			{
				rows.RemoveRange(pageSize, rows.Count - pageSize);
			}

			return new State(OffsetPagination(skip, take, null, hasNextRow, options.Protector), rows);
		};
	}

	// The pagination of an offset page. The token, the offset of the next page, says that page may exist: hasNextRow (the
	// extra row read with the page, or a total left unknown), or a counted total larger than that offset.
	private static Pagination OffsetPagination(int? skip, int? take, int? totalCount, bool hasNextRow, ICursorTokenProtector? protector)
	{
		int pageSize = take ?? 0;
		// Queryable.Skip reads a negative count as 0.
		long nextOffset = take is > 0 ? (long)Math.Max(skip ?? 0, 0) + take.Value : 0;
		string? continuationToken = nextOffset > 0 && (hasNextRow || nextOffset < totalCount)
			? ContinuationToken.ForOffset(nextOffset).Format(protector)
			: null;

		int currentPage = (take, skip) switch
		{
			(not null and > 0, not null and >= 0) => (int)Math.Min(((long)skip.Value / take.Value) + 1, int.MaxValue),
			_ => pageSize > 0 ? 1 : 0
		};

		return Pagination.Create(pageSize, currentPage, continuationToken: continuationToken, totalCount);
	}

	// A keyset page: pageSize + 1 rows after the applied cursor, read once with the pagination they prove. The extra row
	// says a next page exists and is not yielded; the token is the cursor of the last row yielded, or of the extra row for
	// an inclusive cursor (the row the next page starts at). Validated here, when the sequence is created: the page size is
	// the query's Take, a keyset page has no Skip.
	// With totalInRow, each row of the page carries the count of the query (EF Core inlines it): one command, and a count
	// only for an empty page.
	private static Func<CancellationToken, ValueTask<State>> KeysetPageReader(
		IQueryable<T> query,
		CursorOptions<T> cursor,
		PaginationOptions options,
		Func<IQueryable<T>, CancellationToken, ValueTask<long?>> count,
		bool totalInRow)
	{
		(IQueryable<T> normalized, int? skip, int? take, bool readable) = QueryPaginationNormalizer.NormalizePage(query);
		// With its Take read, an unreadable page has a Skip whose count is not a constant.
		if (skip is not null || (!readable && take is not null))
		{
			throw new InvalidOperationException("A keyset page starts after its cursor, not at an offset: remove Skip from the query.");
		}

		if (take is not > 0)
		{
			throw new InvalidOperationException("A keyset page needs its size: end the query with Take(pageSize).");
		}

		int pageSize = take.Value;
		int probe = pageSize == int.MaxValue ? pageSize : pageSize + 1;
		bool inMemory = query.Provider is EnumerableQuery;

		return async cancellationToken =>
		{
			long? counted = null;
			List<T> rows;
			if (inMemory)
			{
				rows = cursor.ReadInMemory(normalized, probe);
			}
			else if (totalInRow)
			{
				List<TotalRow<T>> withTotal = await ReadPageAsync(TotalRow<T>.Of(cursor.ApplyTo(normalized, probe), normalized), cancellationToken)
					.ConfigureAwait(false);
				rows = new List<T>(withTotal.Count);
				foreach (TotalRow<T> row in withTotal)
				{
					rows.Add(row.Item);
				}

				counted = withTotal.Count > 0 ? withTotal[0].Total : null;
			}
			else
			{
				rows = await ReadPageAsync(cursor.ApplyTo(normalized, probe), cancellationToken).ConfigureAwait(false);
			}

			string? next = null;
			if (rows.Count > pageSize)
			{
				next = cursor.FormatToken(rows[cursor.IsInclusive ? pageSize : pageSize - 1], options.Protector);
				rows.RemoveRange(pageSize, rows.Count - pageSize);
			}

			int? totalCount = Total(counted ?? await count(normalized, cancellationToken).ConfigureAwait(false));
			return new State(Pagination.Create(pageSize, 0, next, totalCount), rows);
		};
	}

	private static async ValueTask<List<TRow>> ReadPageAsync<TRow>(IQueryable<TRow> page, CancellationToken cancellationToken)
	{
		List<TRow> rows = [];
		if (page is IAsyncEnumerable<TRow> asynchronous)
		{
			await foreach (TRow row in asynchronous.WithCancellation(cancellationToken).ConfigureAwait(false))
			{
				rows.Add(row);
			}

			return rows;
		}

		foreach (TRow row in page)
		{
			cancellationToken.ThrowIfCancellationRequested();
			rows.Add(row);
		}

		return rows;
	}

	// The query of an asynchronous provider whose total is counted: the count runs before the page's reader opens, so a
	// pagination asked during the enumeration is known and never sends a second command while the reader holds the
	// connection. A failed count fails the enumeration.
	private static async IAsyncEnumerable<T> CountThenReadAsync(
		Core core,
		IQueryable<T> query,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		_ = await core.GetStateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
		await foreach (T row in (query as IAsyncEnumerable<T> ?? query.ToAsyncEnumerable()).WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			yield return row;
		}
	}

	private static async IAsyncEnumerable<T> EnumeratePageAsync(Core core, [EnumeratorCancellation] CancellationToken cancellationToken)
	{
		State state = await core.GetStateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
		foreach (T row in state.Items!)
		{
			yield return row;
		}
	}

	// The computed pagination, published as one task shared by every caller; Items holds the rows of a page read with it
	// (a keyset page, or an offset page whose total is not counted).
	private sealed record State(Pagination Pagination, List<T>? Items);

	/// <summary>
	/// The state shared by an instance and the views returned by <see cref="WithStrategy"/>.
	/// </summary>
	/// <remarks>Its disposal releases <c>owner</c> when set, otherwise <c>source</c>.</remarks>
	private sealed class Core(
		IAsyncEnumerable<T>? source,
		IQueryable<T>? queryable,
		Func<CancellationToken, ValueTask<Pagination>>? paginationFactory,
		Pagination? knownPagination,
		Func<CancellationToken, ValueTask<State>>? pageReader,
		IAsyncDisposable? owner) : IAsyncDisposable, IDisposable
	{
		// Created by the first computation: a sequence whose pagination is never computed needs no lifetime.
		private CancellationTokenSource? _lifetime;
		private Task<State>? _state;
		private Task<Pagination>? _computedPagination;
		private TaskCompletionSource? _disposal;

		public IAsyncEnumerable<T>? Source => source;

		public IQueryable<T>? Queryable => queryable;

		public bool ReadsPage => pageReader is not null;

		public bool IsDisposed => Volatile.Read(ref _disposal) is not null;

		public Task<State>? PublishedState => Volatile.Read(ref _state);

		public Pagination? KnownPagination => knownPagination;

		/// <summary>The pagination once computed (or known from the start), as one task shared by every caller; null
		/// before.</summary>
		public Task<Pagination>? ComputedPagination
		{
			get
			{
				if (Volatile.Read(ref _computedPagination) is { } cached)
				{
					return cached;
				}

				Task<Pagination> created;
				if (knownPagination is { } known)
				{
					// Known from the start: handed out without a computation.
					created = Task.FromResult(known);
				}
				else if (Volatile.Read(ref _state) is { IsCompletedSuccessfully: true } state)
				{
					created = Task.FromResult(state.GetAwaiter().GetResult().Pagination); // completed
				}
				else
				{
					return null;
				}

				return Interlocked.CompareExchange(ref _computedPagination, created, null) ?? created;
			}
		}

		public Task<State> GetStateAsync()
		{
			Task<State>? current = Volatile.Read(ref _state);
			if (current is { IsFaulted: false, IsCanceled: false })
			{
				return current;
			}

			// A known pagination never comes here: ComputedPagination hands it out.
			// Publish before computing: only the caller that wins the exchange runs the computation, so a
			// single-pass source is consumed once. A faulted or cancelled attempt is the comparand, so the
			// next call replaces it with a new attempt.
			TaskCompletionSource<State> published = new(TaskCreationOptions.RunContinuationsAsynchronously);
			Task<State>? winner = Interlocked.CompareExchange(ref _state, published.Task, current);
			if (!ReferenceEquals(winner, current))
			{
				return winner!;
			}

			// Dispose can race this publish: it may have read _state as null (nothing to wait for) and
			// already released the source before this exchange landed. Interlocked.CompareExchange (on
			// _disposal) and this CompareExchange (on _state) are both full fences, so if Dispose's own
			// exchange happened first, it is visible here — bail out without ever calling compute over a
			// possibly-released source. Otherwise Dispose observes the task just published above and waits for
			// it.
			// The lifetime is published before the check below, by a full fence: a Dispose whose exchange lands
			// after that check sees it and cancels it.
			CancellationTokenSource lifetime = Volatile.Read(ref _lifetime)
				?? Interlocked.CompareExchange(ref _lifetime, new CancellationTokenSource(), null)
				?? _lifetime!;

			if (IsDisposed)
			{
				_ = published.TrySetException(new ObjectDisposedException(nameof(Core)));
				return published.Task;
			}

			// A computation that completes synchronously is published as is; only one that waits gets a continuation.
			ValueTask<State> computation = ComputeAsync(lifetime.Token);
			if (computation.IsCompleted)
			{
				CompleteFrom(published, computation);
				return published.Task;
			}

			_ = computation.AsTask().ContinueWith(
				static (computed, target) => ((TaskCompletionSource<State>)target!).TrySetFromTask(computed),
				published,
				CancellationToken.None,
				TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);

			return published.Task;
		}

		/// <summary>
		/// Begins disposal, or joins an already-started (or already-ended) one.
		/// </summary>
		/// <remarks>
		/// <see cref="Dispose"/> and <see cref="DisposeAsync"/> share one <see cref="TaskCompletionSource"/>:
		/// whichever call wins the exchange owns completing it once its own release work ends. Every later
		/// <see cref="DisposeAsync"/> call - from this instance or from another view returned by
		/// <see cref="AsyncPagedEnumerable{T}.WithStrategy"/>, since every view shares this <c>Core</c> - joins
		/// that same task instead of returning as soon as its own check finds disposal already under way; a later
		/// <see cref="Dispose"/> call returns at once, as a synchronous disposal cannot wait.
		/// Without this join, a second view's <see cref="DisposeAsync"/> could return while the first view's
		/// release was still waiting out an in-flight pagination computation still reading the shared source -
		/// letting a caller downstream of it (an owning wrapper completing a reader, for example) race that
		/// read. Calling <see cref="DisposeAsync"/> from inside the pagination computation itself deadlocks
		/// either way: as the first (winning) call, its own wait for that computation to end waits on the very
		/// computation making the call; as a later call joining another view's already in-flight disposal, that
		/// other disposal's own such wait never ends either.
		/// <para>The read of the existing <see cref="TaskCompletionSource"/> is a plain volatile read before the
		/// exchange, so a joiner - overwhelmingly the common case once a sequence is disposed - does not allocate
		/// one only to discard it.</para>
		/// </remarks>
		/// <param name="disposal">The task every caller - winner or joiner - awaits for disposal to end.</param>
		/// <returns>The <see cref="TaskCompletionSource"/> this call must complete when it wins the race, or
		/// <see langword="null"/> when another call already owns it.</returns>
		private TaskCompletionSource? BeginDisposal(out Task disposal)
		{
			TaskCompletionSource? existing = Volatile.Read(ref _disposal);
			if (existing is not null)
			{
				disposal = existing.Task;
				return null;
			}

			TaskCompletionSource created = new(TaskCreationOptions.RunContinuationsAsynchronously);
			TaskCompletionSource? winner = Interlocked.CompareExchange(ref _disposal, created, null);
			disposal = (winner ?? created).Task;
			return winner is null ? created : null;
		}

		public ValueTask DisposeAsync()
		{
			TaskCompletionSource? owned = BeginDisposal(out Task disposal);
			if (owned is not null)
			{
				_ = RunDisposeCoreAsync(owned);
				return new ValueTask(disposal);
			}

			// A joiner. While the owning call's disposal is still in progress, await and observe its real
			// outcome - the resource might still be in use, and its failure is this joiner's failure too.
			// Once it has completed, a later call is idempotent - it must not keep rethrowing that same
			// failure to every caller forever, matching .NET's Dispose guideline (as Disposable/DisposableAsync
			// already do elsewhere in this library) and matching what Dispose() below already does for its own
			// joiners, which never had anything to rethrow to in the first place.
			return disposal.IsCompleted ? default : new ValueTask(disposal);
		}

		// Drives "owned" to completion; nothing ever awaits this method's own returned Task; only "owned" -
		// returned to every caller, winner and joiner alike, by DisposeAsync above - is ever observed. A second,
		// separate faulted Task besides "owned" here would be exactly the kind of task nobody awaits that
		// produces a spurious UnobservedTaskException even when the caller did await and catch "owned"'s own
		// failure.
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Design",
			"CA1031:Do not catch general exception types",
			Justification = "Deliberately not rethrown: nothing awaits this method's own task, only \"owned\" " +
				"(completed on every path below), so rethrowing here would only fault a second, unobserved " +
				"task instead of the one callers actually await. Each catch here captures a failure from one " +
				"step rather than abandoning the remaining ones, mirroring Dispose()'s own \"still run the " +
				"release\" contract for a step that itself fails.")]
		private async Task RunDisposeCoreAsync(TaskCompletionSource owned)
		{
			Exception? pending = null;
			try
			{
				if (Volatile.Read(ref _lifetime) is { } lifetime)
				{
					await lifetime.CancelAsync().ConfigureAwait(false);
				}
			}
			catch (Exception exception)
			{
				// A registered token callback that throws makes CancelAsync itself throw (an AggregateException,
				// unwrapped to its single inner exception by await) only after every callback has run, so the
				// token still ends up genuinely cancelled and the wait and release below must still happen -
				// skipping them would leak the source/lifetime, same as Dispose()'s own Cancel() failure.
				pending = exception;
			}

			// The computation may still be enumerating the source: release nothing before it has ended. Its
			// outcome belongs to its callers.
			if (Volatile.Read(ref _state) is Task inFlight)
			{
				await inFlight.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
			}

			try
			{
				await StartRelease(owner ?? (object?)source).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				// The first failure wins - matching Cancel/Release's own precedence on the synchronous
				// Dispose() path - but the lifetime below still always gets its turn.
				pending ??= exception;
			}
			finally
			{
				Volatile.Read(ref _lifetime)?.Dispose();
			}

			if (pending is not null)
			{
				owned.TrySetException(pending);
				return;
			}

			owned.TrySetResult();
		}

		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Design",
			"CA1031:Do not catch general exception types",
			Justification = "Rethrown below (via ExceptionDispatchInfo.Throw, to preserve its original stack " +
				"trace), after the release this method still has to run or schedule - not directly in the catch, " +
				"so the release is never skipped just because Cancel() itself threw.")]
		public void Dispose()
		{
			TaskCompletionSource? owned = BeginDisposal(out _);
			if (owned is null)
			{
				return;
			}

			ExceptionDispatchInfo? cancelFailure = null;
			try
			{
				Volatile.Read(ref _lifetime)?.Cancel();
			}
			catch (Exception exception)
			{
				// A registered token callback that throws makes Cancel itself throw (an AggregateException)
				// only after every callback has run, so the token still ends up genuinely cancelled and the
				// release below must still happen - skipping it would leak the source/lifetime.
				// Capturing rather than handling it here also keeps "owned" open a little longer: completing
				// it before the release below has actually run (or, for an in-flight computation, before it
				// has even been scheduled to) would let a concurrent joiner see disposal as "done" while the
				// resource is still not released - exactly the race Core's join exists to prevent.
				cancelFailure = ExceptionDispatchInfo.Capture(exception);
			}

			Exception? pending = cancelFailure?.SourceException;

			if (Volatile.Read(ref _state) is { IsCompleted: false } inFlight)
			{
				_ = inFlight.ContinueWith(
					ContinueRelease,
					(this, owned, pending),
					CancellationToken.None,
					TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
			}
			else
			{
				Release(owned, pending);
			}

			cancelFailure?.Throw();
		}

		// The background continuation scheduled by Dispose() above for an in-flight computation. A separate,
		// named method (rather than an inline lambda) so the CA1031 suppression below can be attached to it.
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Design",
			"CA1031:Do not catch general exception types",
			Justification = "Already recorded on the shared TaskCompletionSource by Release before this rethrows. " +
				"Swallowing it here - rather than letting it fault this continuation's own Task, which nothing ever " +
				"awaits - avoids a second, always-unobserved Task carrying the same failure a joiner may already " +
				"have observed through the shared one.")]
		private static void ContinueRelease(Task _, object? target)
		{
			(Core core, TaskCompletionSource disposal, Exception? pending) =
				((Core, TaskCompletionSource, Exception?))target!;
			try
			{
				core.Release(disposal, pending);
			}
			catch
			{
			}
		}

		// Runs synchronously until the first incomplete await, and turns a synchronous throw into a faulted task.
		private async ValueTask<State> ComputeAsync(CancellationToken lifetime) => pageReader is not null
			? await pageReader(lifetime).ConfigureAwait(false)
			: new State(await paginationFactory!(lifetime).ConfigureAwait(false), null);

		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Reliability",
			"CA2012:Use ValueTasks correctly",
			Justification = "Consumed once, after it completed.")]
		private static void CompleteFrom(TaskCompletionSource<State> published, ValueTask<State> computation)
		{
			if (computation.IsCompletedSuccessfully)
			{
				_ = published.TrySetResult(computation.Result);
				return;
			}

			_ = published.TrySetFromTask(computation.AsTask());
		}

		// The synchronous release: the source (or the owner standing for it), then the lifetime, once the source
		// has ended. Its DisposeAsync is started, never blocked on, so an owning AsyncPagedEnumerable hands back its own
		// shared disposal: when it does not complete synchronously, the rest of the release runs as its continuation.
		// The lifetime is disposed even when the source's release fails. The first failure is returned rather than
		// thrown, so an OperationCanceledException is not turned into a cancelled task and lost.
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Design",
			"CA1031:Do not catch general exception types",
			Justification = "Returned to Release, which records it on the shared disposal, once the lifetime is " +
				"disposed too, so a failing release never leaks the lifetime - the same contract as the asynchronous " +
				"path.")]
		private async Task<Exception?> ReleaseResourcesAsync()
		{
			Exception? failure = null;
			try
			{
				await StartRelease(owner ?? (object?)source).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				failure = exception;
			}

			Volatile.Read(ref _lifetime)?.Dispose();
			return failure;
		}

		// IAsyncDisposable first, as on the asynchronous path, so both release a resource through the same method.
		private static ValueTask StartRelease(object? resource)
		{
			switch (resource)
			{
				case IAsyncDisposable asyncDisposable:
					return asyncDisposable.DisposeAsync();
				case IDisposable disposable:
					disposable.Dispose();
					return default;
				default:
					return default;
			}
		}

		/// <summary>
		/// Runs the release and completes <paramref name="owned"/> once it has ended.
		/// </summary>
		/// <remarks>
		/// A failure of the release is rethrown to the caller only when the whole release completes synchronously;
		/// otherwise the caller has returned by then, and the failure is only recorded on <paramref name="owned"/>
		/// for a <see cref="DisposeAsync"/> joiner. <paramref name="owned"/> is always marked observed when it
		/// fails: reading a task's <c>Exception</c> never stops a later <see langword="await"/> of the same task
		/// from still seeing the failure normally, and a failure nobody joins must not be reported as unobserved.
		/// </remarks>
		/// <param name="owned">The disposal's shared <see cref="TaskCompletionSource"/>, completed on every path.</param>
		/// <param name="pending">
		/// An exception <see cref="Dispose"/> already caught from a failing <see cref="CancellationTokenSource.Cancel()"/>
		/// and will rethrow to its own caller once this call returns (immediately, for the synchronous path;
		/// already has, for the background-continuation path, by the time this runs). When set, it - not a
		/// failure of the release itself - is what completes <paramref name="owned"/>, so a joiner observes the
		/// exact same failure <see cref="Dispose"/> itself reports; the release still always runs in full
		/// regardless of <paramref name="pending"/>.
		/// </param>
		private void Release(TaskCompletionSource owned, Exception? pending = null)
		{
			Task<Exception?> release = ReleaseResourcesAsync();
			if (!release.IsCompleted)
			{
				// "owned" completes only once the release has ended, so a joiner never sees disposal as done while
				// a resource is still being released.
				_ = release.ContinueWith(
					static (task, state) =>
					{
						(TaskCompletionSource disposal, Exception? failure) = ((TaskCompletionSource, Exception?))state!;
						_ = Complete(disposal, task.Result, failure);
					},
					(owned, pending),
					CancellationToken.None,
					TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
				return;
			}

			if (Complete(owned, release.Result, pending) is { } failure)
			{
				ExceptionDispatchInfo.Throw(failure);
			}
		}

		// Completes "owned" from the ended release; returns the release's own failure for the caller to rethrow,
		// or null when there is none or when "pending" - which always wins - is what completes "owned".
		private static Exception? Complete(TaskCompletionSource owned, Exception? failure, Exception? pending)
		{
			if (pending is null && failure is null)
			{
				owned.TrySetResult();
				return null;
			}

			owned.TrySetException(pending ?? failure!);
			_ = owned.Task.Exception;
			return pending is null ? failure : null;
		}
	}
}

/// <summary>
/// Provides an asynchronously paged enumerable that uses a factory function to lazily initialize the underlying
/// enumerable sequence.
/// </summary>
/// <remarks>The factory is invoked on first use by any view — the first enumeration or pagination request — and again
/// after a failed attempt, until one succeeds; its result is shared by every view returned by <see cref="WithStrategy"/>: an HTTP response body behind it is read
/// once. A view enumerates the shared sequence with its own strategy; this instance enumerates it with the sequence's
/// own. Disposing any view disposes the shared sequence. Initialization is thread-safe.</remarks>
/// <typeparam name="T">The type of elements in the enumerable sequence.</typeparam>
public sealed class AsyncPagedFactoryEnumerable<T> : IAsyncPagedEnumerable<T>, IDisposable
{
	private readonly Source _source;

	// Null for the enumerable Create(factory) returns, which enumerates the inner sequence as it is; the requested
	// strategy for a view returned by WithStrategy.
	private readonly PaginationStrategy? _override;

	internal AsyncPagedFactoryEnumerable(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory)
		: this(new Source(factory ?? throw new ArgumentNullException(nameof(factory))), strategyOverride: null)
	{
	}

	private AsyncPagedFactoryEnumerable(Source source, PaginationStrategy? strategyOverride)
	{
		_source = source;
		_override = strategyOverride;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		new Enumerator(this, cancellationToken);

	/// <inheritdoc/>
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		IAsyncPagedEnumerable<T> inner = await _source.GetInnerAsync(cancellationToken).ConfigureAwait(false);
		return await ViewOf(inner).GetPaginationAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc/>
	/// <remarks>The view shares this instance's factory call and sequence, and enumerates it with <paramref name="strategy"/>.</remarks>
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		_override == strategy ? this : new AsyncPagedFactoryEnumerable<T>(_source, strategy);

	/// <inheritdoc/>
	/// <remarks>Disposes the sequence shared by every view, through its <c>DisposeAsync</c>: a release that does not
	/// complete synchronously ends in the background.</remarks>
	public void Dispose() => _source.Dispose();

	/// <inheritdoc/>
	/// <remarks>Disposes the sequence shared by every view.</remarks>
	public ValueTask DisposeAsync() => _source.DisposeAsync();

	private IAsyncPagedEnumerable<T> ViewOf(IAsyncPagedEnumerable<T> inner) =>
		_override is { } strategy ? inner.WithStrategy(strategy) : inner;

	/// <summary>The factory call and the sequence it produced, shared by an enumerable and its views.</summary>
	/// <remarks>The lock is never disposed: a <see cref="SemaphoreSlim"/> holds no unmanaged resource unless its wait handle
	/// is read, and disposing it would strand a view still waiting for the first factory call.</remarks>
	private sealed class Source(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<T>>> factory) : IDisposable, IAsyncDisposable
	{
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Reliability",
			"CA2213:Disposable fields should be disposed",
			Justification = "No unmanaged resource unless AvailableWaitHandle is read; disposing it would strand a waiting view.")]
		private readonly SemaphoreSlim _initializationLock = new(1, 1);
		private IAsyncPagedEnumerable<T>? _inner;
		private int _disposed;

		public async ValueTask<IAsyncPagedEnumerable<T>> GetInnerAsync(CancellationToken cancellationToken)
		{
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, typeof(AsyncPagedFactoryEnumerable<T>));
			if (Volatile.Read(ref _inner) is { } ready)
			{
				return ready;
			}

			await _initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, typeof(AsyncPagedFactoryEnumerable<T>));
				if (_inner is { } existing)
				{
					return existing;
				}

				IAsyncPagedEnumerable<T> created = await factory(cancellationToken).ConfigureAwait(false)
					?? throw new InvalidOperationException("The factory of the paged enumerable returned null.");

				// Published before the flag is read, as DisposeAsync sets the flag before it takes the sequence: one of
				// the two sees the other, and whichever takes the sequence back disposes it, once.
				_ = Interlocked.Exchange(ref _inner, created);
				if (Volatile.Read(ref _disposed) != 0)
				{
					if (Interlocked.CompareExchange(ref _inner, null, created) == created)
					{
						await created.DisposeAsync().ConfigureAwait(false);
					}

					ObjectDisposedException.ThrowIf(true, typeof(AsyncPagedFactoryEnumerable<T>));
				}

				return created;
			}
			finally
			{
				_ = _initializationLock.Release();
			}
		}

		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Reliability",
			"CA2012:Use ValueTasks correctly",
			Justification = "Consumed once: read synchronously when complete, otherwise converted to a task.")]
		public void Dispose()
		{
			// IAsyncDisposable, as Core releases: a paged sequence is not necessarily IDisposable. A synchronous
			// Dispose cannot wait: a release still running goes on in the background, its failure observed.
			ValueTask release = DisposeAsync();
			if (release.IsCompleted)
			{
				release.GetAwaiter().GetResult();
				return;
			}

			_ = release.AsTask().ContinueWith(
				static task => _ = task.Exception,
				CancellationToken.None,
				TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
				TaskScheduler.Default);
		}

		public async ValueTask DisposeAsync()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
			{
				return;
			}

			if (Interlocked.Exchange(ref _inner, null) is { } inner)
			{
				await inner.DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	private sealed class Enumerator(AsyncPagedFactoryEnumerable<T> parent, CancellationToken token) : IAsyncPagedEnumerator<T>
	{
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Usage",
			"CA2213:Disposable fields should be disposed",
			Justification = "The enumerator borrows its parent; the parent's shared source owns and disposes the inner sequence.")]
		private readonly AsyncPagedFactoryEnumerable<T> _parent = parent;
		private readonly CancellationToken _token = token;
		private IAsyncPagedEnumerator<T>? _inner;
		private readonly Pagination _fallbackPagination = Pagination.Empty;

		public T Current => _inner is not null ? _inner.Current : default!;

		public ref readonly Pagination Pagination => ref (_inner is not null ? ref _inner.Pagination : ref _fallbackPagination);

		/// <summary>The strategy of the sequence the factory produced; before the first <see cref="MoveNextAsync"/> creates it,
		/// the strategy given to the view, else <see cref="PaginationStrategy.Manual"/>.</summary>
		public PaginationStrategy Strategy => _inner?.Strategy ?? _parent._override ?? PaginationStrategy.Manual;

		public ValueTask<bool> MoveNextAsync()
		{
			if (_token.IsCancellationRequested)
			{
				return AsyncPagedEnumerator.FromExceptionAsync(new OperationCanceledException(_token));
			}

			// Once the inner sequence is created, each item is the inner enumerator's call, without a state machine.
			return _inner is not null ? _inner.MoveNextAsync() : CreateInnerAndMoveNextAsync();
		}

		private async ValueTask<bool> CreateInnerAndMoveNextAsync()
		{
			IAsyncPagedEnumerable<T> inner = await _parent._source.GetInnerAsync(_token).ConfigureAwait(false);
			_inner = _parent.ViewOf(inner).GetAsyncEnumerator(_token);
			return await _inner.MoveNextAsync().ConfigureAwait(false);
		}

		public async ValueTask DisposeAsync()
		{
			if (_inner is not null)
			{
				await _inner.DisposeAsync().ConfigureAwait(false);
			}
		}
	}
}
