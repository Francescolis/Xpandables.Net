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
using System.Data.Common;
using System.Data.Tests.Support;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>A raw query reads one result set: a second one, or an output parameter, fails instead of being lost.</summary>
[Collection(nameof(DataTelemetryTests))]
public sealed class RawSqlResultSetTests
{
	[DataRecord]
	public sealed record Number(long Value);

	[Fact]
	public async Task TrailingResultSet_Throws()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number _ in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
			{
			}
		});

		Assert.Contains("QueryMultipleAsync", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task EarlyBreak_DoesNotCheckTheTrailingSets()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
		{
			Assert.Equal(1, number.Value);
			break;
		}
	}

	[Fact]
	public async Task TrailingStatementWithoutColumns_IsNotAResultSet()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		// Microsoft.Data.Sqlite's NextResult already skips statements without columns, so this cannot catch a regression of the
		// FieldCount filter; the MySQL integration test (Task 6.9) exercises the filter.
		List<Number> rows = [];
		await foreach (Number number in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; CREATE TABLE T (Id INTEGER)"))
		{
			rows.Add(number);
		}

		Assert.Single(rows);
	}

	[Fact]
	public async Task OutputParameter_IsRefused()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = Assert.Throws<ArgumentException>(() => fixture.Repository.QueryRawAsync<Number>(
			"SELECT 1 AS Value",
			[new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) }]));
	}

	[Fact]
	public async Task Procedure_OnSqlite_IsNotSupported()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = Assert.Throws<NotSupportedException>(() => fixture.Repository.QueryRawAsync<Number>(DataCommand.Procedure("p")));
	}

	[Fact]
	public async Task ProcedureWithOutput_OnSqlite_IsReportedAsOutputMisuse()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = Assert.Throws<ArgumentException>(() => fixture.Repository.QueryRawAsync<Number>(
			DataCommand.Procedure("p", new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) })));
	}

	[Fact]
	public async Task ProcedureMethods_OnSqlite_AreNotSupported()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();
		DataRepository<Number> repository = fixture.Repository;

		_ = Assert.Throws<NotSupportedException>(() => repository.QueryProcedureAsync<Number>("p"));
		_ = Assert.Throws<NotSupportedException>(() => repository.QueryProcedureAsync("p", reader => new Number(reader.GetInt64(0))));
		Task<DataCommandResult> execute = repository.ExecuteProcedureAsync("p");
		Assert.True(execute.IsFaulted);
		_ = await Assert.ThrowsAsync<NotSupportedException>(() => execute);
		Task<DataResultSets> multiple = repository.QueryProcedureMultipleAsync("p");
		Assert.True(multiple.IsFaulted);
		_ = await Assert.ThrowsAsync<NotSupportedException>(() => multiple);
	}

	[Fact]
	public async Task ProcedureMethods_CheckTheirArguments()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();
		DataRepository<Number> repository = fixture.Repository;

		SqlParameter[] duplicates = [new SqlParameter { Name = "a", Value = 1 }, new SqlParameter { Name = "@A", Value = 2 }];
		SqlParameter[] output = [new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) }];
		Func<DbDataReader, Number> mapper = reader => new Number(reader.GetInt64(0));

		_ = Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync<Number>(" "));
		_ = Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync<Number>("p", duplicates));
		_ = Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync(" ", mapper));
		_ = Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync("p", mapper, duplicates));
		_ = Assert.Throws<ArgumentException>(() => repository.QueryProcedureAsync("p", mapper, output));
		_ = Assert.Throws<ArgumentException>(() => { _ = repository.ExecuteProcedureAsync(""); });
		_ = Assert.Throws<ArgumentException>(() => { _ = repository.QueryProcedureMultipleAsync("p", duplicates); });
	}

	[Fact]
	public async Task QueryProcedure_RefusesAnOutput()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = Assert.Throws<ArgumentException>(() => fixture.Repository.QueryProcedureAsync<Number>(
			"p",
			[new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) }]));
	}

	[Fact]
	public async Task CommandWithMapper_ReadsRows_AndANullMapperThrows()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		List<long> rows = [];
		await foreach (long value in fixture.Repository.QueryRawAsync(DataCommand.Text("SELECT 7 AS Value"), static reader => reader.GetInt64(0)))
		{
			rows.Add(value);
		}

		Assert.Equal([7L], rows);
		_ = Assert.Throws<ArgumentNullException>(() => fixture.Repository.QueryRawAsync<long>(DataCommand.Text("SELECT 7"), null!));
		_ = Assert.Throws<ArgumentNullException>(() => fixture.Repository.QueryRawAsync<long>("SELECT 7", (Func<DbDataReader, long>)null!));
	}

	[Fact]
	public async Task TrailingResultSet_IsObservedOnceAsAFailure()
	{
		FailureCounter counter = new();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(counter);

		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number _ in fixture.Repository.QueryRawAsync<Number>("SELECT 1 AS Value; SELECT 2 AS Value"))
			{
			}
		});

		Assert.Equal(1, counter.Failed);
		Assert.Equal(0, counter.Executed);
	}

	[Fact]
	public async Task Execute_ReturnsTheRowsAffected()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();
		_ = await fixture.Repository.ExecuteAsync("CREATE TABLE T (Id INTEGER)");

		DataCommandResult result = await fixture.Repository.ExecuteAsync(DataCommand.Text(
			"INSERT INTO T (Id) VALUES (@a), (@b)",
			new SqlParameter { Name = "a", Value = 1 },
			new SqlParameter { Name = "b", Value = 2 }));

		Assert.Equal(2, result.RowsAffected);
	}

	[Fact]
	public void GetOutput_ConvertsMatchesNamesAndReadsNullAsDefault()
	{
		var result = new DataCommandResult(-1, new Dictionary<string, object?> { ["@total"] = 42, ["note"] = DBNull.Value });

		Assert.Equal(-1, result.RowsAffected);
		Assert.Equal(42L, result.GetOutput<long>("Total"));
		Assert.Equal(42, result.GetOutput<int>(":TOTAL"));
		Assert.Null(result.GetOutput<string>("@note"));
	}

	[Fact]
	public void GetOutput_OfAnUnknownName_Throws()
	{
		var result = new DataCommandResult(0);

		_ = Assert.Throws<ArgumentException>(() => result.GetOutput<int>("missing"));
	}

	[Fact]
	public void Constructor_RefusesTheSameNameTwice() =>
		Assert.Throws<ArgumentException>(() => new DataCommandResult(0, new Dictionary<string, object?> { ["@a"] = 1, ["A"] = 2 }));

	[Fact]
	public async Task Execute_String_RefusesAnOutput()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Repository.ExecuteAsync(
			"UPDATE T SET Id = 1",
			[new SqlParameter { Name = "o", Direction = ParameterDirection.Output, Type = typeof(int) }]));
	}

	[Fact]
	public async Task Execute_Command_RefusesAProcedureOnSqlite_AndANullCommand()
	{
		await using SqliteRepositoryFixture fixture = SqliteRepositoryFixture.Unopened();

		_ = await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Repository.ExecuteAsync(DataCommand.Procedure("p")));
		_ = await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Repository.ExecuteAsync((DataCommand)null!));
	}

	[Fact]
	public async Task Execute_Command_OfText_EmitsAnOperationSpan_WithoutATableOrAProcedureTag()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();
		System.Collections.Concurrent.ConcurrentBag<Diagnostics.Activity> stopped = [];

		// The spans of this test only: those of its own trace.
		using Diagnostics.Activity test = new Diagnostics.Activity(nameof(Execute_Command_OfText_EmitsAnOperationSpan_WithoutATableOrAProcedureTag)).Start();
		using var listener = new Diagnostics.ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Data",
			Sample = (ref Diagnostics.ActivityCreationOptions<Diagnostics.ActivityContext> _) => Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
			ActivityStopped = span =>
			{
				if (span.TraceId == test.TraceId)
				{
					stopped.Add(span);
				}
			},
		};
		Diagnostics.ActivitySource.AddActivityListener(listener);

		_ = await fixture.Repository.ExecuteAsync(DataCommand.Text("SELECT 1"));

		Diagnostics.Activity span = Assert.Single(stopped);
		Assert.Equal("SELECT", span.OperationName);
		Assert.Null(span.GetTagItem("db.stored_procedure.name"));
		Assert.Null(span.GetTagItem("db.collection.name"));
	}

	[Fact]
	public async Task Execute_Command_IsObservedOnceAsANonQuery_WithItsRowsAffected()
	{
		RowsRecorder recorder = new();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(recorder);
		_ = await fixture.Repository.ExecuteAsync("CREATE TABLE T (Id INTEGER)");
		recorder.Observed.Clear();

		_ = await fixture.Repository.ExecuteAsync(DataCommand.Text("INSERT INTO T (Id) VALUES (1), (2)"));

		Assert.Equal([(DataCommandOperationType.NonQuery, (int?)2)], recorder.Observed);
	}

	[Fact]
	public async Task Multiple_ReadsEachResultSetInOrder()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text(
			"SELECT 1 AS Value UNION ALL SELECT 2; CREATE TABLE Skipped (Id INTEGER); SELECT 3 AS Value"));

		Assert.Equal([1L, 2L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		Assert.Equal([3L], (await sets.ReadAsync(reader => new Number(reader.GetInt64(0)))).Select(n => n.Value));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.ReadAsync<Number>());
		DataCommandResult result = await sets.CompleteAsync();
		Assert.True(result.RowsAffected >= -1);
	}

	[Fact]
	public async Task CompleteTooEarly_ThenRead_DoesNotSkipTheSet()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		Assert.Equal([1L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());

		Assert.Equal([2L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		_ = await sets.CompleteAsync();
	}

	[Fact]
	public async Task Complete_WithAnUnreadResultSet_Throws()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		_ = await sets.ReadAsync<Number>();

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());
	}

	[Fact]
	public async Task Dispose_WithoutComplete_DoesNotThrow()
	{
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync();

		DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));

		await sets.DisposeAsync();
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => sets.ReadAsync<Number>());
	}

	[Fact]
	public async Task ReadFailure_ThenDispose_ReportsOneFailure()
	{
		FailureCounter interceptor = new();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(interceptor);

		DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 'not a number' AS Value"));
		_ = await Assert.ThrowsAnyAsync<Exception>(() => sets.ReadAsync<long>(static _ => throw new FormatException()));
		await sets.DisposeAsync();

		Assert.Equal(1, interceptor.Failed);
		Assert.Equal(0, interceptor.Executed);
	}

	[Fact]
	public async Task FromMemory_ReadsTheGivenSets_ThenTheResult()
	{
		var result = new DataCommandResult(-1, new Dictionary<string, object?> { ["total"] = 2 });

		await using DataResultSets sets = DataResultSets.FromMemory(result, new[] { new Number(5) }, new[] { new Number(10), new Number(20) });

		Assert.Equal([5L], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		// In memory the rows are already the type asked for: the mapper is not called.
		Assert.Equal([10L, 20L], (await sets.ReadAsync<Number>(_ => throw new InvalidOperationException("not called"))).Select(n => n.Value));
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.ReadAsync<Number>());
		Assert.Equal(2, (await sets.CompleteAsync()).GetOutput<int>("total"));
	}

	[Fact]
	public async Task FromMemory_UnreadSet_FailsComplete()
	{
		await using DataResultSets sets = DataResultSets.FromMemory(new DataCommandResult(0), new[] { new Number(1) });

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.CompleteAsync());
	}

	[Fact]
	public async Task Complete_ObservesOneSuccess()
	{
		FailureCounter counter = new();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(counter);

		await using DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		_ = await sets.ReadAsync<Number>();
		_ = await sets.ReadAsync<Number>();
		_ = await sets.CompleteAsync();

		Assert.Equal(1, counter.Executed);
		Assert.Equal(0, counter.Failed);
	}

	[Fact]
	public async Task Dispose_WithoutComplete_ObservesOneSuccess()
	{
		FailureCounter counter = new();
		await using SqliteRepositoryFixture fixture = await SqliteRepositoryFixture.CreateAsync(counter);

		DataResultSets sets = await fixture.Repository.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value"));
		await sets.DisposeAsync();
		await sets.DisposeAsync();

		Assert.Equal(1, counter.Executed);
		Assert.Equal(0, counter.Failed);
	}

	[Fact]
	public async Task FromMemory_FailuresFaultTheTask_NotTheCall()
	{
		await using DataResultSets sets = DataResultSets.FromMemory(new DataCommandResult(0), new[] { new Number(1) });

		Task<IReadOnlyList<string>> wrongType = sets.ReadAsync<string>();
		Assert.True(wrongType.IsFaulted);
		_ = await Assert.ThrowsAsync<InvalidCastException>(() => wrongType);

		using CancellationTokenSource cancelled = new();
		await cancelled.CancelAsync();
		Task<IReadOnlyList<Number>> read = sets.ReadAsync<Number>(cancelled.Token);
		Assert.True(read.IsCanceled);
		Assert.True(sets.CompleteAsync(cancelled.Token).IsCanceled);

		_ = await sets.ReadAsync<Number>();
		Task<IReadOnlyList<Number>> noneLeft = sets.ReadAsync<Number>();
		Assert.True(noneLeft.IsFaulted);
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => noneLeft);

		_ = await sets.CompleteAsync();
		Task<IReadOnlyList<Number>> disposed = sets.ReadAsync<Number>();
		Assert.True(disposed.IsFaulted);
		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => disposed);
	}

	[Fact]
	public async Task FromMemory_UnreadSet_FaultsCompleteWithoutThrowing()
	{
		await using DataResultSets sets = DataResultSets.FromMemory(new DataCommandResult(0), new[] { new Number(1) });

		Task<DataCommandResult> complete = sets.CompleteAsync();

		Assert.True(complete.IsFaulted);
		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => complete);
	}

	private static (DataRepository<Number> Repository, FakeRepoConnection Connection) FailingCloseRepository(FailureCounter counter)
	{
		var table = new DataTable();
		_ = table.Columns.Add("Value", typeof(long));
		_ = table.Rows.Add(1L);
		var connection = new FakeRepoConnection();
		connection.SetNextReader(new DataEdgeCaseTests.ThrowingOnCloseReader(table.CreateDataReader()));
		var repository = new DataRepository<Number>(
			new DataConnectionScope(connection, SqlDialect.SqlServer),
			new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()),
			counter);
		return (repository, connection);
	}

	[Fact]
	public async Task Dispose_WhenTheReaderFailsToClose_StillDisposesTheCommand_AndRethrows()
	{
		FailureCounter counter = new();
		(DataRepository<Number> repository, FakeRepoConnection connection) = FailingCloseRepository(counter);
		DataResultSets sets = await repository.QueryMultipleAsync(DataCommand.Text("SELECT 1"));

		_ = await Assert.ThrowsAsync<InvalidOperationException>(() => sets.DisposeAsync().AsTask());

		Assert.True(connection.CreatedCommands[^1].IsDisposed);
		Assert.Equal(1, counter.Failed);
		Assert.Equal(0, counter.Executed);
	}

	[Fact]
	public async Task FailedRead_WhenTheReaderFailsToClose_SurfacesTheReadFailure_AndDisposesTheCommand()
	{
		FailureCounter counter = new();
		(DataRepository<Number> repository, FakeRepoConnection connection) = FailingCloseRepository(counter);
		DataResultSets sets = await repository.QueryMultipleAsync(DataCommand.Text("SELECT 1"));

		_ = await Assert.ThrowsAsync<FormatException>(() => sets.ReadAsync<long>(static _ => throw new FormatException()));
		await sets.DisposeAsync();

		Assert.True(connection.CreatedCommands[^1].IsDisposed);
		Assert.Equal(1, counter.Failed);
		Assert.Equal(0, counter.Executed);
	}

	private sealed class RowsRecorder : DataCommandInterceptor
	{
		public List<(DataCommandOperationType Operation, int? Rows)> Observed { get; } = [];

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Observed.Add((context.OperationType, rowsAffected));
			return ValueTask.CompletedTask;
		}
	}

	private sealed class FailureCounter : DataCommandInterceptor
	{
		public int Failed { get; private set; }

		public int Executed { get; private set; }

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Executed++;
			return ValueTask.CompletedTask;
		}

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			Failed++;
			return ValueTask.CompletedTask;
		}
	}
}

/// <summary>A SQLite in-memory repository of <see cref="RawSqlResultSetTests.Number"/>.</summary>
public sealed class SqliteRepositoryFixture : IAsyncDisposable
{
	private readonly Func<ValueTask> _dispose;

	private SqliteRepositoryFixture(DataRepository<RawSqlResultSetTests.Number> repository, Func<ValueTask> dispose)
	{
		Repository = repository;
		_dispose = dispose;
	}

	public DataRepository<RawSqlResultSetTests.Number> Repository { get; }

	public static async Task<SqliteRepositoryFixture> CreateAsync(IDataCommandInterceptor? interceptor = null)
	{
		SqliteDb db = await SqliteDb.CreateAsync();
		return new(db.Repository<RawSqlResultSetTests.Number>(interceptor), db.DisposeAsync);
	}

	/// <summary>A repository whose connection is never opened: for calls that fail before they reach the database.</summary>
	public static SqliteRepositoryFixture Unopened()
	{
		SqliteConnection connection = new("Data Source=:memory:");
		DataConnectionScope scope = new(connection, SqlDialect.SQLite);
		return new(
			new DataRepository<RawSqlResultSetTests.Number>(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper())),
			async () =>
			{
				await scope.DisposeAsync();
				await connection.DisposeAsync();
			});
	}

	public ValueTask DisposeAsync() => _dispose();
}
