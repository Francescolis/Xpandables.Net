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
using System.Data.Tests.Support;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks.Sources;

namespace System.Data.Tests;

/// <summary>
/// The path of a command through the repository: the interceptor callbacks around it, the reader closed with its
/// command, the query checked when it is asked for.
/// </summary>
public sealed class CommandPipelineTests
{
	private static async Task<SqliteDb> RowsAsync()
	{
		SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		_ = await db.ExecuteAsync("INSERT INTO RowWidgets (Id, Name) VALUES (1, 'a'), (2, 'b'), (3, 'c')");
		return db;
	}

	[Fact]
	public async Task An_interceptor_throwing_before_the_command_does_not_stop_it()
	{
		await using SqliteDb db = await RowsAsync();
		string marker = Guid.NewGuid().ToString("N");
		using var listener = new MarkerListener(marker);
		Trace.Listeners.Add(listener);
		try
		{
			Assert.Equal(3, await db.Repository<RowWidget>(new ThrowingOnExecuting(marker, faultAsynchronously: false))
				.QueryAsync(DataQuery.For<RowWidget>().Build()).CountAsync());
			Assert.Equal(3, await db.Repository<RowWidget>(new ThrowingOnExecuting(marker, faultAsynchronously: true))
				.QueryAsync(DataQuery.For<RowWidget>().Build()).CountAsync());
			Assert.Equal(2, listener.Count);
		}
		finally
		{
			Trace.Listeners.Remove(listener);
		}
	}

	[Fact]
	public async Task Stopping_after_the_first_row_closes_the_reader_and_ends_the_command()
	{
		await using SqliteDb db = await RowsAsync();
		var interceptor = new Counting();

		await foreach (RowWidget _ in db.Repository<RowWidget>(interceptor).QueryAsync(DataQuery.For<RowWidget>().Build()))
		{
			break;
		}

		Assert.Equal(1, interceptor.Executing);
		Assert.Equal(1, interceptor.Executed);
		Assert.Equal(3L, await db.ScalarAsync("SELECT COUNT(*) FROM RowWidgets"));
	}

	[Fact]
	public async Task A_query_is_checked_when_it_is_asked_for()
	{
		await using SqliteDb db = await RowsAsync();
		DataRepository<RowWidget> repository = db.Repository<RowWidget>();

		_ = Assert.Throws<ArgumentNullException>(() => repository.QueryAsync<RowWidget>(null!));
		_ = Assert.Throws<ArgumentException>(() => repository.QueryRawAsync<RowWidget>(" "));
	}

	[Fact]
	public async Task A_captured_value_is_read_when_the_sequence_is_enumerated()
	{
		await using SqliteDb db = await RowsAsync();
		int above = 2;
		IAsyncEnumerable<RowWidget> rows = db.Repository<RowWidget>().QueryAsync(DataQuery.For<RowWidget>().Where(w => w.Id > above).Build());

		above = 0;
		Assert.Equal(3, await rows.CountAsync());
		above = 1;
		Assert.Equal(2, await rows.CountAsync());
	}

	[Fact]
	public async Task A_query_of_a_repository_disposed_before_its_enumeration_throws()
	{
		await using SqliteDb db = await RowsAsync();
		var interceptor = new Counting();
		DataRepository<RowWidget> repository = db.Repository<RowWidget>(interceptor);
		IAsyncEnumerable<RowWidget> rows = repository.QueryAsync(DataQuery.For<RowWidget>().Build());
		IAsyncEnumerable<RowWidget> raw = repository.QueryRawAsync<RowWidget>("SELECT Id, Name FROM RowWidgets");

		await repository.DisposeAsync();

		_ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await rows.CountAsync());
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await raw.CountAsync());
		Assert.Equal(0, interceptor.Executing);
	}

	[Fact]
	public async Task A_callback_completed_at_once_is_consumed()
	{
		await using SqliteDb db = await RowsAsync();
		var interceptor = new PooledCallbacks();

		Assert.Equal(3, await db.Repository<RowWidget>(interceptor).QueryAsync(DataQuery.For<RowWidget>().Build()).CountAsync());
		Assert.Equal(3, await db.Repository<RowWidget>(interceptor).QueryAsync(DataQuery.For<RowWidget>().Build()).CountAsync());

		// Each callback reuses one source: it can complete again only once its last result was consumed.
		Assert.Equal(4, interceptor.Consumed);
	}

	[Fact]
	public async Task A_command_whose_parameters_cannot_be_bound_is_disposed()
	{
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<RepoEntity>(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));
		SqlParameter unbound = new() { Name = "p0", ArgumentIndex = 0 };

		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await repository.QueryRawAsync<RepoEntity>("SELECT 1", [unbound]).CountAsync());

		Assert.True(Assert.Single(connection.CreatedCommands).IsDisposed);
	}

	[Fact]
	public async Task A_query_sends_nothing_until_it_is_enumerated_and_honours_the_enumeration_token()
	{
		await using SqliteDb db = await RowsAsync();
		var interceptor = new Counting();
		IAsyncEnumerable<RowWidget> rows = db.Repository<RowWidget>(interceptor).QueryAsync(DataQuery.For<RowWidget>().Build());
		Assert.Equal(0, interceptor.Executing);

		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();
		_ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (RowWidget _ in rows.WithCancellation(cancellation.Token))
			{
			}
		});
		Assert.Equal(3, await rows.CountAsync());
	}

	private sealed class Counting : DataCommandInterceptor
	{
		public int Executing { get; private set; }

		public int Executed { get; private set; }

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Executing++;
			return default;
		}

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Executed++;
			return default;
		}
	}

	/// <summary>Callbacks completed at once from one reused source each, as a pooled implementation completes them.</summary>
	private sealed class PooledCallbacks : DataCommandInterceptor
	{
		private readonly Source _executing = new();
		private readonly Source _executed = new();

		public int Consumed => _executing.Consumed + _executed.Consumed;

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) =>
			_executing.Complete();

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) =>
			_executed.Complete();

		private sealed class Source : IValueTaskSource
		{
			private ManualResetValueTaskSourceCore<bool> _core;
			private bool _pending;

			public int Consumed { get; private set; }

			public ValueTask Complete()
			{
				// A source whose last result was never consumed cannot be completed again.
				Assert.False(_pending, "The previous result of this callback was not consumed.");
				_core.Reset();
				_pending = true;
				_core.SetResult(true);
				return new ValueTask(this, _core.Version);
			}

			public void GetResult(short token)
			{
				_core.GetResult(token);
				_pending = false;
				Consumed++;
			}

			public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

			public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
				_core.OnCompleted(continuation, state, token, flags);
		}
	}

	private sealed class ThrowingOnExecuting(string marker, bool faultAsynchronously) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default) =>
			faultAsynchronously ? FaultAsync() : throw new InvalidOperationException(marker);

		private async ValueTask FaultAsync()
		{
			await Task.Yield();
			throw new InvalidOperationException(marker);
		}
	}

	private sealed class MarkerListener(string marker) : TraceListener
	{
		private readonly StringBuilder _captured = new();

		public int Count { get; private set; }

		public override void Write(string? message) => Capture(message);

		public override void WriteLine(string? message) => Capture(message);

		private void Capture(string? message)
		{
			if (message?.Contains(marker, StringComparison.Ordinal) == true)
			{
				lock (_captured)
				{
					Count++;
					_ = _captured.Append(message);
				}
			}
		}
	}
}
