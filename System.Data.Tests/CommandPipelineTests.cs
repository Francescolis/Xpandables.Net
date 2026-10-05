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
