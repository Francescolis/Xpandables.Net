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
using System.Collections.Concurrent;
using System.Data.Common;
using System.Data.IntegrationTests.Support;
using System.Diagnostics;

using Oracle.ManagedDataAccess.Client;

namespace System.Data.IntegrationTests;

/// <summary>
/// Stored procedures, output parameters and several result sets on each database. The procedures are created before each
/// test; each dialect's class holds the tests its database supports.
/// </summary>
public abstract class ProcedureTests<TFixture>(TFixture db) : IClassFixture<TFixture>, IAsyncLifetime
	where TFixture : DatabaseFixture
{
	protected TFixture Db { get; } = db;

	/// <summary>The statements that create the dialect's procedures, run one by one.</summary>
	protected abstract IEnumerable<string> Setup { get; }

	public async Task InitializeAsync()
	{
		foreach (string statement in Setup)
		{
			await Db.ExecuteAsync(statement);
		}
	}

	public Task DisposeAsync() => Task.CompletedTask;

	/// <summary>Two result sets, then the output (and on SQL Server the return value and the rows affected).</summary>
	protected async Task ReadsBothSetsThenTheOutputsAsync(string name, bool returnValue)
	{
		DataRepository<Number> repository = Db.Repository<Number>();
		var parameters = new List<SqlParameter>
		{
			new() { Name = "id", Value = 5 },
			new() { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) },
		};
		if (returnValue)
		{
			parameters.Add(new() { Name = "ret", Direction = ParameterDirection.ReturnValue, Type = typeof(int) });
		}

		await using DataResultSets sets = await repository.QueryProcedureMultipleAsync(name, parameters);

		Assert.Equal([5], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		Assert.Equal([10, 20], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		DataCommandResult result = await sets.CompleteAsync();
		Assert.Equal(2, result.GetOutput<int>("total"));
		if (returnValue)
		{
			Assert.Equal(7, result.GetOutput<int>("ret"));
			Assert.Equal(-1, result.RowsAffected);
		}
	}

	/// <summary>A text of two queries read as one result set fails after the rows of the first.</summary>
	protected async Task RawQueryTwoSetsThrowsAsync()
	{
		DataRepository<Number> repository = Db.Repository<Number>();
		List<int> rows = [];

		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number number in repository.QueryRawAsync<Number>(DataCommand.Text("SELECT 1 AS Value; SELECT 2 AS Value")))
			{
				rows.Add(number.Value);
			}
		});

		Assert.Equal([1], rows);
	}
}

public sealed class SqlServerProcedureTests(SqlServerFixture db) : ProcedureTests<SqlServerFixture>(db)
{
	protected override IEnumerable<string> Setup =>
	[
		"""
		CREATE OR ALTER PROCEDURE dbo.XpCustomer @id INT, @total INT OUTPUT AS
		BEGIN
		  SET NOCOUNT ON;
		  SELECT @id AS Value;
		  SELECT 10 AS Value UNION ALL SELECT 20;
		  SET @total = 2;
		  RETURN 7;
		END
		""",
		"CREATE OR ALTER PROCEDURE dbo.XpRows @n INT AS BEGIN SET NOCOUNT ON; SELECT TOP (@n) v AS Value FROM (VALUES (1), (2), (3)) AS t(v) ORDER BY v; END",
	];

	[Fact]
	public Task Procedure_ReadsBothSets_ThenTheOutputs() => ReadsBothSetsThenTheOutputsAsync("dbo.XpCustomer", returnValue: true);

	[Fact]
	public Task RawQuery_TwoSets_Throws() => RawQueryTwoSetsThrowsAsync();

	[Fact]
	public async Task SqlServer_ProcedureMethods()
	{
		DataRepository<Number> repository = Db.Repository<Number>();

		Assert.Equal([1, 2, 3], (await repository.QueryProcedureAsync<Number>("dbo.XpRows", [new SqlParameter { Name = "n", Value = 3 }]).ToListAsync()).Select(n => n.Value));
		Assert.Equal([1, 2], await repository.QueryProcedureAsync("dbo.XpRows", reader => reader.GetInt32(0), [new SqlParameter { Name = "n", Value = 2 }]).ToListAsync());

		// @total has no default: it is passed as an input, whose value is not read back (QueryProcedureAsync takes inputs only).
		List<int> rows = [];
		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number number in repository.QueryProcedureAsync<Number>("dbo.XpCustomer", [new SqlParameter { Name = "id", Value = 5 }, new SqlParameter { Name = "total", Value = 0 }]))
			{
				rows.Add(number.Value);
			}
		});
		Assert.Equal([5], rows);

		DataCommandResult result = await repository.ExecuteProcedureAsync("dbo.XpCustomer",
		[
			new SqlParameter { Name = "id", Value = 5 },
			new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) },
			new SqlParameter { Name = "ret", Direction = ParameterDirection.ReturnValue, Type = typeof(int) },
		]);
		Assert.Equal(2, result.GetOutput<int>("total"));
		Assert.Equal(7, result.GetOutput<int>("ret"));
	}

	[Fact]
	public async Task SqlServer_ProcedureInsideASavepoint_IsRolledBackWithIt()
	{
		await Db.RecreateAsync("XpNotes", "CREATE TABLE [XpNotes] ([Id] int PRIMARY KEY)");
		await Db.ExecuteAsync("CREATE OR ALTER PROCEDURE dbo.XpAddNote @id INT AS BEGIN SET NOCOUNT ON; INSERT INTO [XpNotes] ([Id]) VALUES (@id); END");
		DataRepository<Number> repository = Db.Repository<Number>();

		await using (IDataTransaction transaction = await Db.Scope.BeginTransactionAsync())
		{
			await repository.ExecuteAsync(DataCommand.Procedure("dbo.XpAddNote", new SqlParameter { Name = "id", Value = 1 }));
			await using (IDataTransaction savepoint = await Db.Scope.BeginSavepointAsync())
			{
				await repository.ExecuteAsync(DataCommand.Procedure("dbo.XpAddNote", new SqlParameter { Name = "id", Value = 2 }));
				await savepoint.RollbackAsync();
			}

			// The transaction stays usable after the rollback to the savepoint.
			await repository.ExecuteAsync(DataCommand.Procedure("dbo.XpAddNote", new SqlParameter { Name = "id", Value = 3 }));
			await transaction.CommitAsync();
		}

		Assert.Equal([1, 3], await repository.QueryRawAsync<int>("SELECT [Id] FROM [XpNotes] ORDER BY [Id]").ToListAsync());
	}

	[Fact]
	public async Task SqlServer_Procedure_Telemetry_NamesTheProcedure_NotItsText()
	{
		const string span = "NonQuery dbo.XpCustomer";
		var stopped = new ConcurrentBag<Activity>();
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Data",
			Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
			ActivityStopped = activity =>
			{
				if (activity.DisplayName == span)
				{
					stopped.Add(activity);
				}
			},
		};
		ActivitySource.AddActivityListener(listener);
		var chain = new DataCommandInterceptorChain([], telemetry: new DataTelemetryOptions { RecordCommandText = true });

		_ = await Db.Repository<Number>(chain).ExecuteProcedureAsync("dbo.XpCustomer",
		[
			new SqlParameter { Name = "id", Value = 5 },
			new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) },
		]);

		Activity activity = Assert.Single(stopped);
		Assert.Equal("dbo.XpCustomer", activity.GetTagItem("db.stored_procedure.name"));
		Assert.Equal("NonQuery", activity.GetTagItem("db.operation.name"));
		Assert.Null(activity.GetTagItem("db.query.text"));
	}
}

public sealed class MySqlProcedureTests(MySqlFixture db) : ProcedureTests<MySqlFixture>(db)
{
	protected override IEnumerable<string> Setup =>
	[
		"DROP PROCEDURE IF EXISTS XpCustomer",
		"""
		CREATE PROCEDURE XpCustomer(IN id INT, OUT total INT)
		BEGIN
		  SELECT id AS Value;
		  SELECT 10 AS Value UNION ALL SELECT 20;
		  SET total = 2;
		END
		""",
		"DROP PROCEDURE IF EXISTS XpRows",
		"CREATE PROCEDURE XpRows(IN n INT) BEGIN SELECT v AS Value FROM (SELECT 1 AS v UNION ALL SELECT 2 UNION ALL SELECT 3) AS t WHERE v <= n ORDER BY v; END",
	];

	// The status MySQL sends after a procedure's sets is a result without columns: it must not count as unread.
	[Fact]
	public Task Procedure_ReadsBothSets_ThenTheOutputs() => ReadsBothSetsThenTheOutputsAsync("XpCustomer", returnValue: false);

	[Fact]
	public Task RawQuery_TwoSets_Throws() => RawQueryTwoSetsThrowsAsync();

	// The same status after a procedure's one set must not count as a second set of a raw query.
	[Fact]
	public async Task MySql_ProcedureRows_TrailingStatusIsNotAResultSet() =>
		Assert.Equal([1, 2], (await Db.Repository<Number>().QueryProcedureAsync<Number>("XpRows", [new SqlParameter { Name = "n", Value = 2 }]).ToListAsync()).Select(n => n.Value));
}

public sealed class PostgreSqlProcedureTests(PostgreSqlFixture db) : ProcedureTests<PostgreSqlFixture>(db)
{
	protected override IEnumerable<string> Setup =>
	[
		"CREATE OR REPLACE PROCEDURE xp_total(INOUT total INT) LANGUAGE plpgsql AS $$ BEGIN total := total + 1; END $$",
		"CREATE OR REPLACE FUNCTION xp_rows(n INT) RETURNS TABLE(value INT) LANGUAGE sql AS $$ SELECT generate_series(1, n) $$",
		"CREATE OR REPLACE PROCEDURE xp_diff(a INT, INOUT d INT) LANGUAGE plpgsql AS $$ BEGIN d := a - d; END $$",
	];

	// Npgsql calls a procedure with named arguments: the parameters need not follow the declaration order.
	[Fact]
	public async Task PostgreSql_ProcedureParameters_BindByName()
	{
		DataCommandResult result = await Db.Repository<Number>().ExecuteProcedureAsync("xp_diff",
		[
			new SqlParameter { Name = "d", Value = 3, Direction = ParameterDirection.InputOutput, Type = typeof(int) },
			new SqlParameter { Name = "a", Value = 10 },
		]);

		Assert.Equal(7, result.GetOutput<int>("d"));
	}

	[Fact]
	public Task RawQuery_TwoSets_Throws() => RawQueryTwoSetsThrowsAsync();

	[Fact]
	public async Task PostgreSql_ProcedureInOut_AndFunctionRows()
	{
		DataRepository<Number> repository = Db.Repository<Number>();

		DataCommandResult result = await repository.ExecuteProcedureAsync("xp_total",
			[new SqlParameter { Name = "total", Value = 1, Direction = ParameterDirection.InputOutput, Type = typeof(int) }]);
		Assert.Equal(2, result.GetOutput<int>("total"));

		List<Number> rows = await repository.QueryRawAsync<Number>(DataCommand.Text("SELECT value AS \"Value\" FROM xp_rows(@n)", new SqlParameter { Name = "n", Value = 3 })).ToListAsync();
		Assert.Equal([1, 2, 3], rows.Select(n => n.Value));
	}

	// The savepoint waits for the next command; a procedure's call cannot carry it, so it is sent first.
	[Fact]
	public async Task PostgreSql_ProcedureInsideADeferredSavepoint_IsRolledBackWithIt()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(Db);
		await Db.ExecuteAsync("CREATE OR REPLACE PROCEDURE xp_mark(id INT) LANGUAGE plpgsql AS $$ BEGIN INSERT INTO \"Marks\" VALUES (id, 'p'); END $$");

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.ExecuteAsync(DataCommand.Procedure("xp_mark", new SqlParameter { Name = "id", Value = 2 }));
				await savepoint.RollbackAsync();
			}

			// The transaction stays usable after the rollback to the savepoint.
			await session.Marks.ExecuteAsync(DataCommand.Procedure("xp_mark", new SqlParameter { Name = "id", Value = 3 }));
			await transaction.CommitAsync();
		}

		Assert.Equal(2, await session.CountAsync());
		Assert.Equal([1, 3], await session.Marks.QueryRawAsync<int>("SELECT \"Id\" FROM \"Marks\" ORDER BY \"Id\"").ToListAsync());
	}

	// The waiting savepoint is sent with a text of several queries: their result sets are read as if it were not there.
	[Fact]
	public async Task PostgreSql_SeveralSetsInsideADeferredSavepoint_LeaveTheTransactionUsable()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(Db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await using (DataResultSets sets = await session.Marks.QueryMultipleAsync(DataCommand.Text("SELECT 1 AS \"Value\"; SELECT 2 AS \"Value\"")))
				{
					Assert.Equal([1], (await sets.ReadAsync<Number>()).Select(n => n.Value));
					Assert.Equal([2], (await sets.ReadAsync<Number>()).Select(n => n.Value));
					_ = await sets.CompleteAsync();
				}

				await savepoint.RollbackAsync();
			}

			// The transaction stays usable after the rollback to the savepoint.
			await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
			await transaction.CommitAsync();
		}

		Assert.Equal([1, 2], await session.Marks.QueryRawAsync<int>("SELECT \"Id\" FROM \"Marks\" ORDER BY \"Id\"").ToListAsync());
	}
}

/// <summary>ODP.NET runs one statement per command: the two-query raw text has no Oracle form.</summary>
public sealed class OracleProcedureTests(OracleFixture db) : ProcedureTests<OracleFixture>(db)
{
	protected override IEnumerable<string> Setup =>
	[
		"""
		CREATE OR REPLACE PROCEDURE XpCustomer(id IN NUMBER, total OUT NUMBER) AS
		  c1 SYS_REFCURSOR; c2 SYS_REFCURSOR;
		BEGIN
		  OPEN c1 FOR SELECT id AS Value FROM DUAL; DBMS_SQL.RETURN_RESULT(c1);
		  OPEN c2 FOR SELECT 10 AS Value FROM DUAL UNION ALL SELECT 20 FROM DUAL; DBMS_SQL.RETURN_RESULT(c2);
		  total := 2;
		END;
		""",
		"""
		CREATE OR REPLACE PROCEDURE XpCursor(rows OUT SYS_REFCURSOR) AS
		BEGIN
		  OPEN rows FOR SELECT 10 AS Value FROM DUAL UNION ALL SELECT 20 FROM DUAL;
		END;
		""",
		"CREATE OR REPLACE PROCEDURE XpDiff(a IN NUMBER, d IN OUT NUMBER) AS BEGIN d := a - d; END;",
		"""
		CREATE OR REPLACE PROCEDURE XpTwoSets(id IN NUMBER) AS
		  c1 SYS_REFCURSOR; c2 SYS_REFCURSOR;
		BEGIN
		  OPEN c1 FOR SELECT id AS Value FROM DUAL; DBMS_SQL.RETURN_RESULT(c1);
		  OPEN c2 FOR SELECT 10 AS Value FROM DUAL; DBMS_SQL.RETURN_RESULT(c2);
		END;
		""",
	];

	// Two implicit results read as one result set: the rows of the first are given, then the second throws.
	[Fact]
	public async Task Oracle_ProcedureRows_TwoImplicitResults_Throws()
	{
		List<int> rows = [];

		_ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (Number number in Db.Repository<Number>().QueryProcedureAsync<Number>("XpTwoSets", [new SqlParameter { Name = "id", Value = 5 }]))
			{
				rows.Add(number.Value);
			}
		});

		Assert.Equal([5], rows);
	}

	// XpDiff(a, d) with the parameters out of declaration order: d first, then a.
	private static SqlParameter[] Reversed() =>
	[
		new() { Name = "d", Value = 3, Direction = ParameterDirection.InputOutput, Type = typeof(int) },
		new() { Name = "a", Value = 10 },
	];

	// ConfigureCommands' hook, given to the scope as DataBuilder gives it: ODP.NET then binds by name.
	[Fact]
	public async Task Oracle_ConfigureCommands_BindByName_TakesTheParametersInAnyOrder()
	{
		DbConnection connection = Db.ProviderFactory.CreateConnection()!;
		connection.ConnectionString = Db.FullConnectionString;
		await using var scope = new DataConnectionScope(connection, SqlDialect.Oracle, new DataConnectionScopeOptions { ConfigureCommand = static command => ((OracleCommand)command).BindByName = true });
		var repository = new DataRepository<Number>(scope, new DataSqlServiceAccessor(Db.Builder, Db.Mapper));

		DataCommandResult result = await repository.ExecuteProcedureAsync("XpDiff", Reversed());

		Assert.Equal(7, result.GetOutput<int>("d"));
	}

	// The default ODP.NET binds by position: d's value goes to a and a's to d, which is not read back.
	[Fact]
	public async Task Oracle_WithoutTheHook_BindsByPosition()
	{
		DataCommandResult result = await Db.Repository<Number>().ExecuteProcedureAsync("XpDiff", Reversed());

		Assert.Equal(3, result.GetOutput<int>("d"));
	}

	[Fact]
	public Task Oracle_ImplicitResults_ThenTheOutput() => ReadsBothSetsThenTheOutputsAsync("XpCustomer", returnValue: false);

	[Fact]
	public async Task Oracle_RefCursor_IsAResultSet()
	{
		var cursor = new SqlParameter
		{
			Name = "rows",
			Direction = ParameterDirection.Output,
			Configure = static p => ((OracleParameter)p).OracleDbType = OracleDbType.RefCursor,
		};

		await using DataResultSets sets = await Db.Repository<Number>().QueryProcedureMultipleAsync("XpCursor", [cursor]);

		Assert.Equal([10, 20], (await sets.ReadAsync<Number>()).Select(n => n.Value));
		_ = await sets.CompleteAsync();
	}

	[Fact]
	public async Task Oracle_AnonymousBlock_Output()
	{
		DataCommandResult result = await Db.Repository<Number>().ExecuteAsync(
			DataCommand.Text("BEGIN :total := 41 + 1; END;", new SqlParameter { Name = "total", Direction = ParameterDirection.Output, Type = typeof(int) }));

		Assert.Equal(42, result.GetOutput<int>("total"));
	}
}

[DataRecord]
public sealed record Number(int Value);
