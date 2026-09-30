using System.Data.Common;
using System.Data.Tests.Support;
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

/// <summary>The transaction rules closed by System.Data D4 (backlog M5, M6, M9).</summary>
public sealed class DataTransactionFinalisationTests
{
	private static Task<SqliteDb> CreateAsync() => SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");

	[Fact] // M5
	public async Task Participant_AfterItsOuterCompleted_RollbackThrows_DisposeDoesNothing()
	{
		await using SqliteDb db = await CreateAsync();
		IDataTransaction outer = await db.Scope.BeginTransactionAsync();
		IDataTransaction inner = await db.Scope.BeginTransactionAsync();
		await outer.CommitAsync();

		InvalidOperationException error = Assert.Throws<InvalidOperationException>(inner.Rollback);
		inner.Dispose();

		Assert.Contains("outer transaction", error.Message, StringComparison.Ordinal);
		Assert.False(inner.IsRolledBack);
	}

	[Fact] // final review M-b: an ambient transaction the connection never joined does not refuse a local savepoint
	public async Task LocalTransaction_UnderAnUnjoinedAmbient_StillTakesASavepoint()
	{
		await using SqliteDb db = await CreateAsync();
		await using IDataTransaction local = await db.Scope.BeginTransactionAsync();

		using (new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled))
		{
			await using IDataTransaction savepoint = await db.Scope.BeginSavepointAsync();
			await savepoint.CommitAsync();
		}

		await local.CommitAsync();
	}

	[Fact] // M6
	public void RollbackOnlyCommit_WhoseRollbackFails_KeepsTheMessage_WithTheFailureInside()
	{
		using var scope = new DataConnectionScope(new StubConnection(failRollback: true), SqlDialect.SqlServer);
		IDataTransaction outer = scope.BeginTransaction();
		scope.BeginTransaction().Rollback();                     // the participant refuses: rollback-only

		InvalidOperationException error = Assert.Throws<InvalidOperationException>(outer.Commit);

		Assert.Contains("inner transaction", error.Message, StringComparison.Ordinal);
		Assert.Equal("rollback failed", error.InnerException?.Message);
	}

	[Theory] // M9
	[InlineData(SqlDialect.SqlServer, 32)]
	[InlineData(SqlDialect.PostgreSql, 63)]
	[InlineData(SqlDialect.MySql, 64)]
	[InlineData(SqlDialect.Oracle, 128)]
	public void SavepointName_LongerThanTheDialectAllows_Throws(SqlDialect dialect, int limit)
	{
		using var scope = new DataConnectionScope(new StubConnection(failRollback: false), dialect);
		_ = scope.BeginTransaction();

		ArgumentException error = Assert.Throws<ArgumentException>(() => scope.BeginSavepoint(new string('a', limit + 1)));
		using IDataTransaction accepted = scope.BeginSavepoint(new string('a', limit));

		Assert.Contains(limit.ToString(Globalization.CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
	}

	[SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "No command is created.")]
	private sealed class StubConnection(bool failRollback) : DbConnection
	{
		private ConnectionState _state = ConnectionState.Closed;

		[AllowNull]
		public override string ConnectionString { get; set; } = "";

		public override string Database => "stub";

		public override string DataSource => "stub";

		public override string ServerVersion => "1";

		public override ConnectionState State => _state;

		public override void ChangeDatabase(string databaseName) { }

		public override void Close() => _state = ConnectionState.Closed;

		public override void Open() => _state = ConnectionState.Open;

		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new StubTransaction(this, failRollback);

		protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
	}

	private sealed class StubTransaction(DbConnection connection, bool failRollback) : DbTransaction
	{
		public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

		protected override DbConnection DbConnection => connection;

		public override void Commit() { }

		public override void Rollback()
		{
			if (failRollback)
			{
				throw new InvalidOperationException("rollback failed");
			}
		}

		public override void Save(string savepointName) { }

		public override void Release(string savepointName) { }

		public override void Rollback(string savepointName) { }
	}
}
