using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>
/// <c>First</c> reads one row and <c>Single</c> two — in the SQL, not by abandoning a reader of every match — and a
/// query of one row lets the provider stop after it (<see cref="CommandBehavior.SingleRow"/>).
/// </summary>
public sealed class FirstSingleLimitTests : IAsyncLifetime
{
	private readonly SqliteConnection _sqlite = new("Data Source=:memory:");
	private readonly List<(string Sql, CommandBehavior Behavior)> _commands = [];
	private DataConnectionScope _scope = null!;
	private DataRepository<LimitedRow> _repository = null!;

	public async Task InitializeAsync()
	{
		await _sqlite.OpenAsync();
		await using (SqliteCommand create = _sqlite.CreateCommand())
		{
			create.CommandText = "CREATE TABLE LimitedRows (Id INTEGER, Name TEXT); INSERT INTO LimitedRows VALUES (1, 'a'), (2, 'b'), (3, 'b');";
			_ = await create.ExecuteNonQueryAsync();
		}

		_scope = new DataConnectionScope(new RecordingConnection(_sqlite, _commands), SqlDialect.SQLite);
		_repository = new DataRepository<LimitedRow>(_scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));
	}

	public async Task DisposeAsync()
	{
		await _repository.DisposeAsync();
		await _scope.DisposeAsync();
		await _sqlite.DisposeAsync();
	}

	[Fact]
	public async Task First_ReadsOneRow()
	{
		LimitedRow first = await _repository.QueryFirstAsync(DataQuery.For<LimitedRow>().OrderBy(r => r.Id).Select(r => r));

		Assert.Equal(1, first.Id);
		(string sql, CommandBehavior behavior) = Assert.Single(_commands);
		Assert.Contains("LIMIT", sql, StringComparison.Ordinal);
		Assert.True(behavior.HasFlag(CommandBehavior.SingleRow));
	}

	[Fact]
	public async Task FirstOrDefault_ReadsOneRow()
	{
		LimitedRow? none = await _repository.QueryFirstOrDefaultAsync(DataQuery.For<LimitedRow>().Where(r => r.Id > 9).Select(r => r));

		Assert.Null(none);
		Assert.Contains("LIMIT", Assert.Single(_commands).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Single_ReadsTwoRows_ToFindASecond()
	{
		LimitedRow single = await _repository.QuerySingleAsync(DataQuery.For<LimitedRow>().Where(r => r.Name == "a").Select(r => r));
		await Assert.ThrowsAsync<InvalidOperationException>(
			() => _repository.QuerySingleAsync(DataQuery.For<LimitedRow>().Where(r => r.Name == "b").Select(r => r)));
		await Assert.ThrowsAsync<InvalidOperationException>(
			() => _repository.QuerySingleOrDefaultAsync(DataQuery.For<LimitedRow>().Select(r => r)));

		Assert.Equal(1, single.Id);
		Assert.All(_commands, command =>
		{
			Assert.Contains("LIMIT", command.Sql, StringComparison.Ordinal);
			Assert.False(command.Behavior.HasFlag(CommandBehavior.SingleRow));
		});
	}

	[Fact]
	public async Task ALowerLimitOfTheQuery_IsKept()
	{
		LimitedRow? row = await _repository.QuerySingleOrDefaultAsync(
			DataQuery.For<LimitedRow>().Where(r => r.Name == "b").OrderBy(r => r.Id).Take(1).Select(r => r));

		// Take(1) is lower than Single's two: the query keeps it, and reads one row.
		Assert.Equal(2, row!.Id);
		Assert.True(Assert.Single(_commands).Behavior.HasFlag(CommandBehavior.SingleRow));
	}

	[Fact]
	public async Task AHigherLimitOfTheQuery_IsLowered()
	{
		LimitedRow first = await _repository.QueryFirstAsync(DataQuery.For<LimitedRow>().OrderBy(r => r.Id).Take(10).Select(r => r));

		Assert.Equal(1, first.Id);
		Assert.True(Assert.Single(_commands).Behavior.HasFlag(CommandBehavior.SingleRow));
	}

	[Table("LimitedRows")]
	public sealed class LimitedRow
	{
		public int Id { get; set; }

		public string? Name { get; set; }
	}

	/// <summary>Records the text and the behavior of every reader it executes.</summary>
	private sealed class RecordingConnection(SqliteConnection inner, List<(string, CommandBehavior)> commands) : DbConnection
	{
		[AllowNull]
		public override string ConnectionString
		{
			get => inner.ConnectionString;
			set => inner.ConnectionString = value;
		}

		public override string Database => inner.Database;
		public override string DataSource => inner.DataSource;
		public override string ServerVersion => inner.ServerVersion;
		public override ConnectionState State => inner.State;
		public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);
		public override void Open() => inner.Open();
		public override void Close() { }
		protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);
		protected override DbCommand CreateDbCommand() => new RecordingCommand(inner.CreateCommand(), commands);
	}

	private sealed class RecordingCommand(SqliteCommand inner, List<(string, CommandBehavior)> commands) : DbCommand
	{
		[AllowNull]
		public override string CommandText
		{
			get => inner.CommandText;
			set => inner.CommandText = value;
		}

		public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
		public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
		public override bool DesignTimeVisible { get => inner.DesignTimeVisible; set => inner.DesignTimeVisible = value; }
		public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
		protected override DbConnection? DbConnection { get => inner.Connection; set { } }
		protected override DbParameterCollection DbParameterCollection => inner.Parameters;
		protected override DbTransaction? DbTransaction { get => inner.Transaction; set => inner.Transaction = (SqliteTransaction?)value; }
		public override void Cancel() => inner.Cancel();
		public override int ExecuteNonQuery() => inner.ExecuteNonQuery();
		public override object? ExecuteScalar() => inner.ExecuteScalar();
		public override void Prepare() => inner.Prepare();
		protected override DbParameter CreateDbParameter() => inner.CreateParameter();

		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
		{
			commands.Add((inner.CommandText, behavior));
			return inner.ExecuteReader(behavior);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}

			base.Dispose(disposing);
		}
	}
}
