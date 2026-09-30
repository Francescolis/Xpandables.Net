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
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(interceptor).QueryPagedAsync(DataQuery.For<Note>().Skip(0).Take(2).Build());

		Task<List<Note>> reading = page.ToListAsync().AsTask();
		await interceptor.Paused.WaitAsync(TimeSpan.FromSeconds(10));    // the page reader is about to open
		Task<Pagination> pagination = page.GetPaginationAsync();
		interceptor.Resume();

		Assert.Equal(2, (await reading.WaitAsync(TimeSpan.FromSeconds(10))).Count);
		Assert.Equal(3, (await pagination.WaitAsync(TimeSpan.FromSeconds(10))).TotalCount);
	}

	[Fact] // Review Focus 4
	public async Task Pagination_WhenTheReaderFailsBeforeItsFirstRow_Counts()
	{
		await using SqliteDb db = await NotesAsync();
		using var cancel = new CancellationTokenSource();
		IAsyncPagedEnumerable<Note> page = db.Repository<Note>(new CancellingInterceptor(cancel))
			.QueryPagedAsync(DataQuery.For<Note>().Skip(0).Take(1).Build());

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Note _ in page.WithCancellation(cancel.Token))
			{
			}
		});
		Pagination pagination = await page.GetPaginationAsync().WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(3, pagination.TotalCount);
	}

	/// <summary>Holds the page reader before it opens, until resumed.</summary>
	private sealed class PausingInterceptor : DataCommandInterceptor
	{
		private readonly TaskCompletionSource _paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task Paused => _paused.Task;

		public void Resume() => _resume.TrySetResult();

		public override async ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			if (context.OperationType == DataCommandOperationType.Reader)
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
