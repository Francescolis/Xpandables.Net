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
using System.Data;
using System.Events.DomainEvents;

namespace System.Events.Data;

/// <summary>
/// The SQL of a global read, per database: the rows of every stream in commit order, and only those below the database's
/// low-water mark — no transaction that could still commit a lower position is open — so that a reader never moves past a
/// row that commits later.
/// </summary>
internal interface IEventStoreDialect
{
	/// <summary>The committed, not deleted rows after the <c>@after_*</c> position, in position order, at most
	/// <c>@take</c>: the record's columns, then the commit position (a <c>BIGINT</c>) last.</summary>
	string ReadAll(EventTable table);

	/// <summary>The commit position and the sequence of the last committed row; no row when the table is empty.</summary>
	string Head(EventTable table);

	/// <summary>The parameters of <see cref="ReadAll"/>.</summary>
	SqlParameter[] ReadAllParameters(EventPosition after, int take, string deletedStatus);

	/// <summary>The variant of <paramref name="dialect"/>.</summary>
	/// <exception cref="NotSupportedException">The database is not SQL Server, PostgreSQL or SQLite.</exception>
	static IEventStoreDialect For(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => SqlServerEventStoreDialect.Instance,
		SqlDialect.PostgreSql => PostgreSqlEventStoreDialect.Instance,
		SqlDialect.SQLite => SqliteEventStoreDialect.Instance,
		_ => throw new NotSupportedException(
			$"Reading all streams in commit order needs SQL Server, PostgreSQL or SQLite; the event store runs on {dialect}."),
	};
}

/// <summary>SQL Server: the <c>CommitToken</c> <c>rowversion</c> is the position, and <c>MIN_ACTIVE_ROWVERSION()</c> the
/// lowest rowversion of an open transaction. It is read in a statement of its own before the SELECT, so that a SELECT
/// under READ_COMMITTED_SNAPSHOT (a snapshot per statement) sees every row below it. Inside a SNAPSHOT transaction the
/// SELECT would see the transaction's earlier snapshot, without the rows committed since below the mark: the statements
/// refuse it when a transaction is open (<c>@@TRANCOUNT</c>; a pooled connection keeps the level of its last
/// transaction) at that level (<c>transaction_isolation_level</c> 5; a session sees its own row of
/// <c>sys.dm_exec_sessions</c> without <c>VIEW SERVER STATE</c>).</summary>
internal sealed class SqlServerEventStoreDialect : IEventStoreDialect
{
	public static SqlServerEventStoreDialect Instance { get; } = new();

	private const string RefuseSnapshot = """
		IF @@TRANCOUNT > 0 AND (SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID) = 5
			THROW 50000, N'A global read of the event store cannot run inside a SNAPSHOT transaction: its snapshot can predate rows committed below MIN_ACTIVE_ROWVERSION(), which it would skip. Read outside the SNAPSHOT transaction.', 1;
		""";

	public string ReadAll(EventTable table) => $"""
		{RefuseSnapshot}
		DECLARE @lwm BINARY(8) = MIN_ACTIVE_ROWVERSION();
		SELECT TOP (@take) {table.Columns}, CAST({table.CommitToken} AS BIGINT) AS [CommitPosition]
		FROM {table.Table}
		WHERE {table.CommitToken} > CAST(@after_commit AS BINARY(8)) AND {table.CommitToken} < @lwm AND {table.Status} <> @deleted
		ORDER BY {table.CommitToken};
		""";

	public string Head(EventTable table) => $"""
		{RefuseSnapshot}
		DECLARE @lwm BINARY(8) = MIN_ACTIVE_ROWVERSION();
		SELECT TOP (1) CAST({table.CommitToken} AS BIGINT), {table.Sequence}
		FROM {table.Table}
		WHERE {table.CommitToken} < @lwm
		ORDER BY {table.CommitToken} DESC;
		""";

	public SqlParameter[] ReadAllParameters(EventPosition after, int take, string deletedStatus) =>
	[
		new() { Name = "after_commit", Value = after.Commit },
		new() { Name = "take", Value = take },
		new() { Name = "deleted", Value = deletedStatus },
	];
}

/// <summary>PostgreSQL: the <c>CommitToken</c> <c>xid8</c> (the writing transaction's id), then the sequence, is the
/// position, and <c>pg_snapshot_xmin(pg_current_snapshot())</c> the oldest transaction still running when the statement
/// starts: every row of a lower transaction id has committed or never will.</summary>
internal sealed class PostgreSqlEventStoreDialect : IEventStoreDialect
{
	public static PostgreSqlEventStoreDialect Instance { get; } = new();

	public string ReadAll(EventTable table) => $"""
		SELECT {table.Columns}, CAST(CAST({table.CommitToken} AS text) AS bigint) AS "CommitPosition"
		FROM {table.Table}
		WHERE ({table.CommitToken}, {table.Sequence}) > (CAST(CAST(@after_commit AS text) AS xid8), @after_sequence)
			AND {table.CommitToken} < pg_snapshot_xmin(pg_current_snapshot())
			AND {table.Status} <> @deleted
		ORDER BY {table.CommitToken}, {table.Sequence}
		LIMIT @take
		""";

	public string Head(EventTable table) => $"""
		SELECT CAST(CAST({table.CommitToken} AS text) AS bigint), {table.Sequence}
		FROM {table.Table}
		WHERE {table.CommitToken} < pg_snapshot_xmin(pg_current_snapshot())
		ORDER BY {table.CommitToken} DESC, {table.Sequence} DESC
		LIMIT 1
		""";

	public SqlParameter[] ReadAllParameters(EventPosition after, int take, string deletedStatus) =>
	[
		new() { Name = "after_commit", Value = after.Commit },
		new() { Name = "after_sequence", Value = after.Sequence },
		new() { Name = "take", Value = take },
		new() { Name = "deleted", Value = deletedStatus },
	];
}

/// <summary>SQLite: one writer at a time and an <c>AUTOINCREMENT</c> sequence, so sequences commit in order and the
/// sequence alone is the position.</summary>
internal sealed class SqliteEventStoreDialect : IEventStoreDialect
{
	public static SqliteEventStoreDialect Instance { get; } = new();

	public string ReadAll(EventTable table) => $"""
		SELECT {table.Columns}, {table.Sequence} AS "CommitPosition"
		FROM {table.Table}
		WHERE {table.Sequence} > @after_sequence AND {table.Status} <> @deleted
		ORDER BY {table.Sequence}
		LIMIT @take
		""";

	public string Head(EventTable table) => $"""
		SELECT {table.Sequence}, {table.Sequence}
		FROM {table.Table}
		ORDER BY {table.Sequence} DESC
		LIMIT 1
		""";

	public SqlParameter[] ReadAllParameters(EventPosition after, int take, string deletedStatus) =>
	[
		new() { Name = "after_sequence", Value = after.Sequence },
		new() { Name = "take", Value = take },
		new() { Name = "deleted", Value = deletedStatus },
	];
}

/// <summary>
/// The quoted names of an event record's table for one database, from the record's generated metadata, and the soft
/// delete's tombstone statement.
/// </summary>
/// <remarks>Quoted and qualified by the definition the database is written with (<see cref="IDataConnectionScope.Definition"/>),
/// as its repositories write them: on SQLite the bare table name, or the schema as an attached database with
/// <see cref="SqliteDialect.SchemaAsAttachedDatabase"/>.</remarks>
/// <param name="Table">The qualified table.</param>
/// <param name="Columns">The record's columns, comma-separated.</param>
/// <param name="CommitToken">The commit-token column (not mapped by the record).</param>
/// <param name="Sequence">The sequence column.</param>
/// <param name="Status">The status column.</param>
/// <param name="Tombstone">The INSERT of a tombstone: a copy of the stream's head row (so that every column of a custom
/// record is filled) at the next version, under a new key, with the deleted status, an empty payload and the deletion
/// time; its parameters are marked with the definition's prefix (<see cref="SqlDialectDefinition.ParameterPrefix"/>).
/// Both deletes run it (a soft delete, and a hard delete at an expected version): a custom record with a unique
/// constraint on another copied column makes them fail with the database's own exception.</param>
/// <param name="TombstoneParameters">The names of <paramref name="Tombstone"/>'s parameters, in the order of their
/// placeholders, each written once: a provider that binds by position (<see cref="SqlDialectDefinition.BindsParametersByPosition"/>)
/// takes them in that order.</param>
internal sealed record EventTable(
	string Table,
	string Columns,
	string CommitToken,
	string Sequence,
	string Status,
	string Tombstone,
	IReadOnlyList<string> TombstoneParameters)
{
	public static EventTable Of(DataRecordMetadata metadata, SqlDialectDefinition sql)
	{
		string Column(string property) =>
			sql.QuoteIdentifier(metadata.Columns.First(column => column.PropertyName == property).ColumnName);

		string table = sql.QualifyTable(metadata.Schema, metadata.Table);

		// System.Data writes the prefix only into the SQL it generates: this statement is written with it, and its
		// parameters are listed as their placeholders are written.
		var parameters = new List<string>();
		string Placeholder(string name)
		{
			parameters.Add(name);
			return sql.ParameterPrefix + name;
		}

		// The columns an insert writes (not the database-generated ones), each from a parameter or the head row's own.
		DataColumnMetadata[] written = [.. metadata.Columns.Where(column => column.Generation == DataColumnGeneration.None)];
		string values = string.Join(", ", written.Select(column => column.PropertyName switch
		{
			nameof(IDataEvent.KeyId) => Placeholder(TombstoneKey),
			nameof(IDataEventDomain.StreamVersion) => Placeholder(TombstoneVersion),
			nameof(IDataEvent.Status) => Placeholder(TombstoneStatus),
			nameof(IDataEvent.EventName) => Placeholder(TombstoneName),
			nameof(IDataEventDomain.EventData) => Placeholder(TombstoneData),
			nameof(IDataEvent.CreatedOn) => Placeholder(TombstoneCreated),
			nameof(IDataEvent.DeletedOn) => Placeholder(TombstoneDeleted),
			nameof(IDataEvent.UpdatedOn) => "NULL",
			_ => sql.QuoteIdentifier(column.ColumnName),
		}));
		string where =
			$"WHERE {Column(nameof(IDataEventDomain.StreamId))} = {Placeholder(TombstoneStream)} " +
			$"AND {Column(nameof(IDataEventDomain.StreamVersion))} = {Placeholder(TombstoneHead)}";

		return new EventTable(
			table,
			string.Join(", ", metadata.Columns.Select(column => sql.QuoteIdentifier(column.ColumnName))),
			sql.QuoteIdentifier("CommitToken"),
			Column(nameof(IDataEvent.Sequence)),
			Column(nameof(IDataEvent.Status)),
			$"INSERT INTO {table} ({string.Join(", ", written.Select(column => sql.QuoteIdentifier(column.ColumnName)))}) " +
			$"SELECT {values} FROM {table} {where}",
			parameters);
	}

	/// <summary>The tombstone's new key.</summary>
	public const string TombstoneKey = "tombstone_key";

	/// <summary>The tombstone's version: the head's plus one.</summary>
	public const string TombstoneVersion = "tombstone_version";

	/// <summary>The tombstone's status.</summary>
	public const string TombstoneStatus = "tombstone_status";

	/// <summary>The tombstone's event name.</summary>
	public const string TombstoneName = "tombstone_name";

	/// <summary>The tombstone's payload.</summary>
	public const string TombstoneData = "tombstone_data";

	/// <summary>The tombstone's creation time.</summary>
	public const string TombstoneCreated = "tombstone_created";

	/// <summary>The tombstone's deletion time.</summary>
	public const string TombstoneDeleted = "tombstone_deleted";

	/// <summary>The stream whose head row is copied.</summary>
	public const string TombstoneStream = "tombstone_stream";

	/// <summary>The version of the head row copied.</summary>
	public const string TombstoneHead = "tombstone_head";
}

/// <summary>A row of a global read and its position.</summary>
/// <typeparam name="TEntity">The record type.</typeparam>
/// <param name="Entity">The row.</param>
/// <param name="Position">Its position.</param>
internal readonly record struct GlobalRow<TEntity>(TEntity Entity, EventPosition Position);
