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
using System.Runtime.CompilerServices;

namespace System.Events.Data;

/// <summary>
/// The outbox claim of one database: one statement that reads the claimable events in sequence order without waiting for
/// the rows another claim holds, keeps those whose partition key has no unfinished event outside the claim, and marks them
/// claimed on the database's clock; and the check that a claimable event remains. SQL Server, PostgreSQL and SQLite, the
/// databases of the event table scripts.
/// </summary>
/// <remarks>
/// <para>Written for the definition the database is written with (<see cref="IDataConnectionScope.Definition"/>), as its
/// repositories write their SQL: the table qualified (<see cref="SqlDialectDefinition.QualifyTable"/>), the columns named by
/// the record's generated metadata and quoted (<see cref="SqlDialectDefinition.QuoteIdentifier"/>), the placeholders marked
/// with <see cref="SqlDialectDefinition.ParameterPrefix"/>.</para>
/// <para>Parameters: <c>take</c>, <c>claim</c>, <c>leaseMs</c>, <c>maxAttempts</c>, <c>skipParked</c> (0 or 1) and
/// <c>now</c> (the <c>UpdatedOn</c> stamp) for <see cref="Claim"/>; <c>maxAttempts</c> and <c>skipParked</c> for
/// <see cref="AnyClaimable"/>. <see cref="ClaimParameters"/> and <see cref="AnyClaimableParameters"/> list them in the
/// order of their first placeholder, the order the store creates them in; a placeholder written again binds by name, as
/// the three databases bind. No parameter is a string: the partition keys are compared column to column, so an index on
/// a <c>VARCHAR</c> key column serves the comparison whatever type the provider gives a string.</para>
/// <para><see cref="Claim"/> returns, per claimed row, the columns of KeyId, EventName, EventVersion, PartitionKey,
/// CorrelationId, CausationId, EventData, CreatedOn, AttemptCount, Sequence, TraceParent and TraceState, in that
/// order.</para>
/// </remarks>
internal sealed class OutboxSql
{
	// The properties whose columns the claim returns, in the order the store reads them.
	private static readonly string[] Returned =
		["KeyId", "EventName", "EventVersion", "PartitionKey", "CorrelationId", "CausationId", "EventData", "CreatedOn", "AttemptCount", "Sequence", "TraceParent",
		"TraceState"];

	private OutboxSql(string claim, IReadOnlyList<string> claimParameters, string anyClaimable, IReadOnlyList<string> anyClaimableParameters)
	{
		Claim = claim;
		ClaimParameters = claimParameters;
		AnyClaimable = anyClaimable;
		AnyClaimableParameters = anyClaimableParameters;
	}

	/// <summary>The claim statement.</summary>
	public string Claim { get; }

	/// <summary>The names of <see cref="Claim"/>'s parameters, in the order of their first placeholder.</summary>
	public IReadOnlyList<string> ClaimParameters { get; }

	/// <summary>A query returning a row when a claimable event remains that no other claim holds.</summary>
	public string AnyClaimable { get; }

	/// <summary>The names of <see cref="AnyClaimable"/>'s parameters, in the order of their first placeholder.</summary>
	public IReadOnlyList<string> AnyClaimableParameters { get; }

	/// <summary>The statements of <typeparamref name="TDataEventOutbox"/>'s table for <paramref name="sql"/>, built once per
	/// definition.</summary>
	/// <exception cref="NotSupportedException">The database is not SQL Server, PostgreSQL or SQLite.</exception>
	public static OutboxSql For<TDataEventOutbox>(SqlDialectDefinition sql)
		where TDataEventOutbox : class =>
		Cache<TDataEventOutbox>.Statements.GetValue(sql, static sql => Build(DataRecords.Get<TDataEventOutbox>(), sql));

	// One entry per definition a database is written with (a definition set with DataBuilder.UseSqlDialect qualifies the
	// table as the repositories do), as the event store caches its EventTable.
	private static class Cache<TDataEventOutbox>
	{
		public static readonly ConditionalWeakTable<SqlDialectDefinition, OutboxSql> Statements = new();
	}

	private static OutboxSql Build(DataRecordMetadata metadata, SqlDialectDefinition sql)
	{
		string table = sql.QualifyTable(metadata.Schema, metadata.Table);
		string Q(string property) => sql.QuoteIdentifier(metadata.Columns.First(column => column.PropertyName == property).ColumnName);
		var claim = new Placeholders(sql.ParameterPrefix);
		var any = new Placeholders(sql.ParameterPrefix);
		(string claimSql, string anySql) = sql.Dialect switch
		{
			SqlDialect.SqlServer => SqlServer(table, Q, claim, any),
			SqlDialect.PostgreSql => PostgreSql(table, Q, claim, any),
			SqlDialect.SQLite => Sqlite(table, Q, claim, any),
			_ => throw new NotSupportedException($"The outbox claim supports SQL Server, PostgreSQL and SQLite, not {sql.Dialect}."),
		};
		return new OutboxSql(claimSql, claim.Names, anySql, any.Names);
	}

	// Marks the placeholders with the definition's prefix and lists their names in the order they are first written.
	private sealed class Placeholders(string prefix)
	{
		private readonly List<string> _names = [];

		public IReadOnlyList<string> Names => _names;

		public string this[string name]
		{
			get
			{
				if (!_names.Contains(name))
				{
					_names.Add(name);
				}

				return prefix + name;
			}
		}
	}

	// Claimable on the database's clock: pending or failed and due, unclaimed; or claimed under an expired lease.
	private static string Claimable(string row, string now, Func<string, string> q, Placeholders ph) =>
		$"{row}.{q("AttemptCount")} < {ph["maxAttempts"]} AND (({row}.{q("Status")} IN ('PENDING', 'ONERROR') AND {row}.{q("ClaimId")} IS NULL " +
		$"AND ({row}.{q("NextAttemptOn")} IS NULL OR {row}.{q("NextAttemptOn")} <= {now})) " +
		$"OR ({row}.{q("Status")} = 'PROCESSING' AND {row}.{q("NextAttemptOn")} IS NOT NULL AND {row}.{q("NextAttemptOn")} <= {now}))";

	// Not finished: pending, failing or claimed. With skipParked, a parked row (at the attempt limit and not held under a
	// live lease, as the store counts it parked) is finished; a row claimed for its last attempt is not, while its lease runs.
	private static string Unfinished(string row, string now, Func<string, string> q, Placeholders ph) =>
		$"{row}.{q("Status")} IN ('PENDING', 'ONERROR', 'PROCESSING') AND ({ph["skipParked"]} = 0 OR {row}.{q("AttemptCount")} < {ph["maxAttempts"]} " +
		$"OR ({row}.{q("Status")} = 'PROCESSING' AND {row}.{q("NextAttemptOn")} IS NOT NULL AND {row}.{q("NextAttemptOn")} > {now}))";

	// The row waits behind an earlier event of its key that is unfinished and not claimable now.
	private static string NotBehindAWaitingEvent(string table, string row, string now, Func<string, string> q, Placeholders ph, string hint) =>
		$"({row}.{q("PartitionKey")} IS NULL OR NOT EXISTS (SELECT 1 FROM {table} p{hint} WHERE {row}.{q("PartitionKey")} IS NOT NULL " +
		$"AND p.{q("PartitionKey")} = {row}.{q("PartitionKey")} AND p.{q("Sequence")} < {row}.{q("Sequence")} " +
		$"AND {Unfinished("p", now, q, ph)} AND NOT ({Claimable("p", now, q, ph)})))";

	// The candidate stays when no earlier event of its key is unfinished outside the candidates: one another claim holds is.
	private static string NotBehindAnotherClaim(string table, string candidates, string now, Func<string, string> q, Placeholders ph) =>
		$"(c.{q("PartitionKey")} IS NULL OR NOT EXISTS (SELECT 1 FROM {table} p WHERE c.{q("PartitionKey")} IS NOT NULL " +
		$"AND p.{q("PartitionKey")} = c.{q("PartitionKey")} AND p.{q("Sequence")} < c.{q("Sequence")} " +
		$"AND {Unfinished("p", now, q, ph)} AND p.{q("KeyId")} NOT IN (SELECT {q("KeyId")} FROM {candidates})))";

	private static string Columns(string prefix, Func<string, string> q) =>
		string.Join(", ", Returned.Select(property => prefix + q(property)));

	private static (string Claim, string AnyClaimable) SqlServer(string table, Func<string, string> q, Placeholders claim, Placeholders any)
	{
		const string Now = "SYSUTCDATETIME()";

		// The candidates' UPDLOCKs last until the update: the store runs the statement in a transaction. The key check runs
		// before the update takes its exclusive locks, and the update seeks its own rows only: a claim that waits (a read of
		// a row another claim is updating) holds no lock that claim waits for. A deadlock the database still reports is
		// retried by the store.
		string claimSql = $"""
			DECLARE @c TABLE ({q("KeyId")} UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, {q("PartitionKey")} VARCHAR(100) NULL, {q("Sequence")} BIGINT NOT NULL);
			INSERT INTO @c ({q("KeyId")}, {q("PartitionKey")}, {q("Sequence")})
			SELECT TOP ({claim["take"]}) o.{q("KeyId")}, o.{q("PartitionKey")}, o.{q("Sequence")}
			FROM {table} o WITH (UPDLOCK, READPAST, ROWLOCK)
			WHERE {Claimable("o", Now, q, claim)} AND {NotBehindAWaitingEvent(table, "o", Now, q, claim, "")}
			ORDER BY o.{q("Sequence")};
			DELETE c FROM @c c WHERE NOT {NotBehindAnotherClaim(table, "@c", Now, q, claim)};
			UPDATE t SET t.{q("Status")} = 'PROCESSING', t.{q("ClaimId")} = {claim["claim"]}, t.{q("ErrorMessage")} = NULL,
			    t.{q("NextAttemptOn")} = DATEADD(MILLISECOND, {claim["leaseMs"]}, {Now}), t.{q("AttemptCount")} = t.{q("AttemptCount")} + 1,
			    t.{q("UpdatedOn")} = {claim["now"]}
			OUTPUT {Columns("inserted.", q)}
			FROM @c c INNER JOIN {table} t WITH (FORCESEEK, ROWLOCK) ON t.{q("KeyId")} = c.{q("KeyId")};
			""";
		string anySql = $"""
			SELECT TOP (1) 1 FROM {table} o WITH (READPAST)
			WHERE {Claimable("o", Now, q, any)} AND {NotBehindAWaitingEvent(table, "o", Now, q, any, " WITH (READPAST)")};
			""";
		return (claimSql, anySql);
	}

	private static (string Claim, string AnyClaimable) PostgreSql(string table, Func<string, string> q, Placeholders claim, Placeholders any)
	{
		// timestamptz, as the event tables' times, at the statement's start (not the caller's transaction's): DataFunctions.UtcNow()
		// writes the same.
		const string Now = "statement_timestamp()";

		string claimSql = $"""
			WITH candidates AS (
			    SELECT o.{q("KeyId")}, o.{q("PartitionKey")}, o.{q("Sequence")}
			    FROM {table} o
			    WHERE {Claimable("o", Now, q, claim)} AND {NotBehindAWaitingEvent(table, "o", Now, q, claim, "")}
			    ORDER BY o.{q("Sequence")}
			    LIMIT {claim["take"]}
			    FOR UPDATE SKIP LOCKED
			), eligible AS (
			    SELECT c.{q("KeyId")} FROM candidates c WHERE {NotBehindAnotherClaim(table, "candidates", Now, q, claim)}
			)
			UPDATE {table} t SET {q("Status")} = 'PROCESSING', {q("ClaimId")} = {claim["claim"]}, {q("ErrorMessage")} = NULL,
			    {q("NextAttemptOn")} = {Now} + {claim["leaseMs"]} * INTERVAL '1 millisecond', {q("AttemptCount")} = t.{q("AttemptCount")} + 1,
			    {q("UpdatedOn")} = {claim["now"]}
			FROM eligible e
			WHERE t.{q("KeyId")} = e.{q("KeyId")}
			RETURNING {Columns("t.", q)};
			""";
		string anySql = $"""
			SELECT 1 FROM {table} o
			WHERE {Claimable("o", Now, q, any)} AND {NotBehindAWaitingEvent(table, "o", Now, q, any, "")}
			LIMIT 1
			FOR UPDATE SKIP LOCKED;
			""";
		return (claimSql, anySql);
	}

	private static (string Claim, string AnyClaimable) Sqlite(string table, Func<string, string> q, Placeholders claim, Placeholders any)
	{
		// SQLite's clock in the text Microsoft.Data.Sqlite writes for a DateTime (milliseconds, no trailing fractional zeros),
		// as DataFunctions.UtcNow() and its date arithmetic write it (SqliteDialect.WriteUtcNow, WriteDateAdd): it compares
		// with the stored times to the millisecond.
		const string Now = "rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')";

		// One writer at a time: the statement needs no lock hint.
		string claimSql = $"""
			WITH candidates AS (
			    SELECT o.{q("KeyId")}, o.{q("PartitionKey")}, o.{q("Sequence")}
			    FROM {table} o
			    WHERE {Claimable("o", Now, q, claim)} AND {NotBehindAWaitingEvent(table, "o", Now, q, claim, "")}
			    ORDER BY o.{q("Sequence")}
			    LIMIT {claim["take"]}
			)
			UPDATE {table} SET {q("Status")} = 'PROCESSING', {q("ClaimId")} = {claim["claim"]}, {q("ErrorMessage")} = NULL,
			    {q("NextAttemptOn")} = rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now', CAST(({claim["leaseMs"]}) / 1000.0 AS TEXT) || ' seconds'), '0'), '.'),
			    {q("AttemptCount")} = {q("AttemptCount")} + 1, {q("UpdatedOn")} = {claim["now"]}
			WHERE {q("KeyId")} IN (SELECT c.{q("KeyId")} FROM candidates c WHERE {NotBehindAnotherClaim(table, "candidates", Now, q, claim)})
			RETURNING {Columns("", q)};
			""";
		string anySql = $"""
			SELECT 1 FROM {table} o
			WHERE {Claimable("o", Now, q, any)} AND {NotBehindAWaitingEvent(table, "o", Now, q, any, "")}
			LIMIT 1;
			""";
		return (claimSql, anySql);
	}
}
