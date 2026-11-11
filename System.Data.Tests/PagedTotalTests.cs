using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>A page carries its total on its first row: a pagination request made while the page opens waits for it.</summary>
public sealed class PagedTotalTests
{
	private static Task<SqliteDb> NotesAsync() => SqliteDb.CreateAsync(
		"CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)",
		"INSERT INTO Notes (Id, Text) VALUES (1, 'a'), (2, 'b'), (3, 'c')");

	[Fact]
	public async Task Pagination_RequestedBeforeTheFirstRow_WaitsForIt()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new PausingInterceptor();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().OrderBy(note => note.Id).Skip(0).Take(2).Build());

		Task<List<Note>> reading = page.ToListAsync().AsTask();
		await interceptor.Paused.WaitAsync(TimeSpan.FromSeconds(10));    // the page reader is about to open
		Task<Pagination> pagination = page.GetPaginationAsync();
		interceptor.Resume();

		Assert.Equal(2, (await reading.WaitAsync(TimeSpan.FromSeconds(10))).Count);
		Assert.Equal(3, (await pagination.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
	}

	[Fact]
	public async Task Pagination_WhenTheReaderFailsBeforeItsFirstRow_Counts()
	{
		await using SqliteDb db = await NotesAsync();
		using var cancel = new CancellationTokenSource();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(new CancellingInterceptor(cancel))
			.QueryPagedAsync(DataQuery.For<Note>().OrderBy(note => note.Id).Skip(0).Take(1).Build());

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Note _ in page.WithCancellation(cancel.Token))
			{
			}
		});
		Pagination pagination = await page.GetPaginationAsync().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(3, pagination.TotalCount);
	}

	[Fact]
	public async Task UnorderedPagedQuery_Throws()
	{
		await using SqliteDb db = await NotesAsync();
		DataRepository<Note> repository = db.Repository<Note>();

		Assert.Throws<InvalidOperationException>(() => repository.QueryPagedAsync(DataQuery.For<Note>().Skip(0).Take(1).Build()));
	}

	[Fact] // a second enumeration must not steal the first one's settlement — even refused, since the scope runs one operation at a time
	public async Task Pagination_WaitingOnAPage_WhileASecondEnumerationRuns_Completes()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new PausingInterceptor();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().OrderBy(note => note.Id).Skip(0).Take(2).Build());

		Task<List<Note>> first = page.ToListAsync().AsTask();
		await interceptor.Paused.WaitAsync(TimeSpan.FromSeconds(10));    // the first page's reader is about to open
		Task<Pagination> pagination = page.GetPaginationAsync();
		interceptor.PauseOnlyOnce();
		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
			() => page.ToListAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
		// The first page still reads: a pagination asked now waits for its first row instead of counting on the busy scope.
		Task<Pagination> afterRefusal = page.GetPaginationAsync();
		interceptor.Resume();

		Assert.Contains("in use", refused.Message, StringComparison.Ordinal);
		Assert.Equal(2, (await first.WaitAsync(TimeSpan.FromSeconds(10))).Count);
		Assert.Equal(3, (await pagination.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
		Assert.Equal(3, (await afterRefusal.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
	}

	[Fact] // a refused enumeration must not mark the page closed while the first one still reads
	public async Task Pagination_AfterARefusedEnumeration_WaitsForTheReadingPage()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new PausingInterceptor();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().OrderBy(note => note.Id).Skip(0).Take(2).Build());

		Task<List<Note>> first = page.ToListAsync().AsTask();
		await interceptor.Paused.WaitAsync(TimeSpan.FromSeconds(10));    // the first page's reader is about to open
		interceptor.PauseOnlyOnce();
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => page.ToListAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
		Task<Pagination> pagination = page.GetPaginationAsync();
		interceptor.Resume();

		Assert.Equal(2, (await first.WaitAsync(TimeSpan.FromSeconds(10))).Count);
		Assert.Equal(3, (await pagination.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
	}

	// Two refused enumerations, one after the other: the pagination still waits for the one page that reads. This guards the
	// sequential order; two enumerations refused at once, from two threads, is a race this test does not reproduce.
	[Fact]
	public async Task Pagination_AfterTwoRefusedEnumerations_WaitsForTheReadingPage()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new PausingInterceptor();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().OrderBy(note => note.Id).Skip(0).Take(2).Build());

		Task<List<Note>> first = page.ToListAsync().AsTask();
		await interceptor.Paused.WaitAsync(TimeSpan.FromSeconds(10));    // the first page's reader is about to open
		interceptor.PauseOnlyOnce();
		Task<List<Note>> second = page.ToListAsync().AsTask();
		Task<List<Note>> third = page.ToListAsync().AsTask();
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => second.WaitAsync(TimeSpan.FromSeconds(10)));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => third.WaitAsync(TimeSpan.FromSeconds(10)));
		Task<Pagination> pagination = page.GetPaginationAsync();
		interceptor.Resume();

		Assert.Equal(2, (await first.WaitAsync(TimeSpan.FromSeconds(10))).Count);
		Assert.Equal(3, (await pagination.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
	}

	/// <summary>Holds the page reader before it opens, until resumed.</summary>
	private sealed class PausingInterceptor : DataCommandInterceptor
	{
		private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task Paused => _paused.Task;

		private int _pausedOnce;

		public void Resume() => _resume.TrySetResult();

		/// <summary>Lets the readers after the first one through.</summary>
		public void PauseOnlyOnce() => _pausedOnce = 1;

		public override async ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			if (context.OperationType == DataCommandOperationType.Reader && Interlocked.Exchange(ref _pausedOnce, 1) == 0)
			{
				_paused.TrySetResult();
				await _resume.Task.ConfigureAwait(false);
			}
		}
	}

	/// <summary>Cancels the page's enumeration as its reader opens: the page fails before its first row.</summary>
	private sealed class CancellingInterceptor(CancellationTokenSource cancel) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			if (context.OperationType == DataCommandOperationType.Reader)
			{
				cancel.Cancel();
			}

			return ValueTask.CompletedTask;
		}
	}
}
