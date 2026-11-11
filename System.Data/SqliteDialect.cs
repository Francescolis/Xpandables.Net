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
namespace System.Data;

/// <summary>
/// The SQLite dialect: double-quoted identifiers, <c>LIMIT … OFFSET</c> paging, no <c>RIGHT</c> or <c>FULL</c> joins, and
/// case-sensitive string tests written without <c>LIKE</c> (which ignores ASCII case on SQLite). Derive from it to adjust
/// SQLite's SQL; the shared instance is <see cref="SqlDialectDefinition.Sqlite"/>.
/// </summary>
public class SqliteDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.SQLite;

	/// <summary>
	/// Gets whether a table's schema is written as the name of an attached database (<c>"sales"."Customers"</c>). By
	/// default SQLite, which has no schemas, gets the bare table (<c>"Customers"</c>), so schema-qualified entities work
	/// on a plain database.
	/// </summary>
	public bool SchemaAsAttachedDatabase { get; init; }

	/// <inheritdoc/>
	public override string QualifyTable(string? schema, string table) =>
		SchemaAsAttachedDatabase ? base.QualifyTable(schema, table) : QuoteIdentifier(table);

	/// <inheritdoc/>
	public override string ParameterPrefix => "@";

	/// <inheritdoc/>
	public override string LimitKeyword => "LIMIT";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => false;

	/// <inheritdoc/>
	/// <remarks>Each <c>IN</c> list stays within the 999 host parameters older SQLite builds accept.</remarks>
	public override int MaxInClauseValues => 900;

	/// <inheritdoc/>
	/// <remarks>SQLite 3.32 and later, as bundled by Microsoft.Data.Sqlite, accept 32766 host parameters (SQLITE_MAX_VARIABLE_NUMBER).</remarks>
	public override int MaxParametersPerCommand => 32766;

	/// <inheritdoc/>
	public override int MaxRowsPerInsert => int.MaxValue;

	/// <inheritdoc/>
	/// <remarks>
	/// A private in-memory database (<c>Data Source=:memory:</c>; the URI <c>file::memory:</c> or a named
	/// <c>file:notes?mode=memory</c>, its cache not shared; or <c>Mode=Memory</c> without <c>Cache=Shared</c>) lives only while
	/// its one connection is open. A shared-cache in-memory database (<c>cache=shared</c> in the URI, or the
	/// <c>Cache=Shared</c> keyword) lives while any connection to it is open, so its connection goes back to the pool as
	/// usual. An empty or absent <c>Data Source</c> (an empty connection string included) opens a private temporary
	/// database on disk, deleted when its connection closes: its connection is kept too. A connection string
	/// <see cref="Common.DbConnectionStringBuilder"/> cannot read is not one.
	/// </remarks>
	public override bool KeepsConnectionOpen(string? connectionString)
	{
		if (string.IsNullOrEmpty(connectionString))
		{
			return true;
		}

		var builder = new Common.DbConnectionStringBuilder();
		try
		{
			builder.ConnectionString = connectionString;
		}
		catch (ArgumentException)
		{
			return false;
		}

		bool sharedCache = builder.TryGetValue("Cache", out object? cache) && cache is string cacheMode
			&& cacheMode.Equals("Shared", StringComparison.OrdinalIgnoreCase);
		string path = (builder.TryGetValue("Data Source", out object? source) || builder.TryGetValue("DataSource", out source)
			|| builder.TryGetValue("Filename", out source)) && source is string text ? text : string.Empty;

		if (path.Length == 0 || path.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		// The URI form (file::memory:, or a named file:notes?mode=memory) is private unless the URI or the keyword shares its cache.
		if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
			&& (path.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase) || path.Contains("mode=memory", StringComparison.OrdinalIgnoreCase)))
		{
			return !sharedCache && !path.Contains("cache=shared", StringComparison.OrdinalIgnoreCase);
		}

		return builder.TryGetValue("Mode", out object? mode) && mode is string modeText
			&& modeText.Equals("Memory", StringComparison.OrdinalIgnoreCase) && !sharedCache;
	}

	/// <inheritdoc/>
	public override bool SupportsRightAndFullJoins => false;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '"', '"');

	/// <inheritdoc/>
	/// <remarks>SQLite requires <c>LIMIT</c> before <c>OFFSET</c>; <c>LIMIT -1</c> means no limit.</remarks>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (take is SqlFragment fetch)
		{
			writer.Write(" LIMIT ").Write(fetch);
			if (skip is SqlFragment offset)
			{
				writer.Write(" OFFSET ").Write(offset);
			}
		}
		else if (skip is SqlFragment offset)
		{
			writer.Write(" LIMIT -1 OFFSET ").Write(offset);
		}
	}

	/// <inheritdoc/>
	/// <remarks><c>||</c> returns NULL when an operand is NULL on SQLite: each operand is coalesced to the empty string.</remarks>
	public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(COALESCE(").Write(left).Write(", '') || COALESCE(").Write(right).Write(", ''))");
	}

	/// <inheritdoc/>
	/// <remarks>SQLite's <c>LOG</c> is base 10: the natural logarithm is <c>LN</c>.</remarks>
	public override void WriteMathFunction(SqlWriter writer, string methodName, IReadOnlyList<SqlFragment> arguments)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(arguments);
		if (methodName == "Log")
		{
			writer.Write("LN(").Write(arguments[0]).Write(')');
			return;
		}

		base.WriteMathFunction(writer, methodName, arguments);
	}

	/// <inheritdoc/>
	public override void WriteLength(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("LENGTH(").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteSubstring(SqlWriter writer, SqlFragment operand, SqlFragment oneBasedStart, SqlFragment? length)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("SUBSTR(").Write(operand).Write(", ").Write(oneBasedStart);
		if (length is SqlFragment count)
		{
			writer.Write(", ").Write(count);
		}

		writer.Write(')');
	}

	/// <inheritdoc/>
	public override void WriteIndexOf(SqlWriter writer, SqlFragment operand, SqlFragment search)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(INSTR(").Write(operand).Write(", ").Write(search).Write(") - 1)");
	}

	/// <inheritdoc/>
	public override void WriteTrim(SqlWriter writer, SqlTrimKind kind, SqlFragment operand, SqlFragment? characters, int count)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (characters is SqlFragment set)
		{
			string function = kind switch
			{
				SqlTrimKind.Start => "ltrim(",
				SqlTrimKind.End => "rtrim(",
				_ => "trim(",
			};
			writer.Write(function).Write(operand).Write(", ").Write(set).Write(')');
			return;
		}

		if (kind == SqlTrimKind.Both)
		{
			writer.Write("TRIM(").Write(operand).Write(')');
			return;
		}

		base.WriteTrim(writer, kind, operand, characters, count);
	}

	/// <inheritdoc/>
	public override void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		switch (part)
		{
			case SqlDatePart.Millisecond:
				writer.Write("CAST(ROUND((julianday(").Write(operand).Write(") - CAST(julianday(").Write(operand)
					.Write(") AS INTEGER)) * 86400000) % 1000 AS INTEGER)");
				return;
			case SqlDatePart.Quarter:
				writer.Write("((CAST(strftime('%m', ").Write(operand).Write(") AS INTEGER) + 2) / 3)");
				return;
		}

		string format = part switch
		{
			SqlDatePart.Year => "%Y",
			SqlDatePart.Month => "%m",
			SqlDatePart.Day => "%d",
			SqlDatePart.Hour => "%H",
			SqlDatePart.Minute => "%M",
			SqlDatePart.Second => "%S",
			SqlDatePart.DayOfYear => "%j",
			SqlDatePart.DayOfWeek => "%w",
			_ => throw new NotSupportedException($"Date part '{part}' is not supported."),
		};
		writer.Write("CAST(strftime('").Write(format).Write("', ").Write(operand).Write(") AS INTEGER)");
	}

	/// <inheritdoc/>
	public override void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("datetime(date(").Write(operand).Write("))");
	}

	/// <inheritdoc/>
	/// <remarks>The result keeps the milliseconds (<c>strftime('%Y-%m-%d %H:%M:%f', …)</c>, the text of
	/// <see cref="WriteUtcNow"/>: <c>datetime()</c> would cut it to the whole second), without trailing fractional zeros,
	/// as Microsoft.Data.Sqlite writes a <see cref="DateTime"/>: a computed date and a parameter at the same instant are
	/// the same text, so they compare as dates. SQLite rounds sub-millisecond ticks to the millisecond, so equality with a
	/// parameter holds to the millisecond.</remarks>
	public override void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		string unit = interval switch
		{
			SqlDateInterval.Year => "years",
			SqlDateInterval.Month => "months",
			SqlDateInterval.Day => "days",
			SqlDateInterval.Hour => "hours",
			SqlDateInterval.Minute => "minutes",
			SqlDateInterval.Second => "seconds",
			SqlDateInterval.Millisecond => "seconds",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported."),
		};

		writer.Write("rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', ").Write(operand).Write(", CAST(");
		if (interval == SqlDateInterval.Millisecond)
		{
			writer.Write('(').Write(amount).Write(") / 1000.0");
		}
		else
		{
			writer.Write(amount);
		}

		writer.Write(" AS TEXT) || ' ").Write(unit).Write("'), '0'), '.')");
	}

	/// <inheritdoc/>
	/// <remarks>SQLite (3.35 and later) returns the columns with <c>RETURNING</c>; a stored generated column is reported with its new value.</remarks>
	public override void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(insert);
		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns).Write(" VALUES ").Write(insert.Values).Write(" RETURNING ");
		WriteReturnedColumns(writer, insert.Returned);
	}

	/// <inheritdoc/>
	/// <remarks>SQLite (3.35 and later) returns the columns with <c>RETURNING</c>.</remarks>
	public override void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(update);
		writer.Write("UPDATE ").Write(update.Table).Write(" SET ").Write(update.SetClause).Write(" WHERE ").Write(update.WhereClause).Write(" RETURNING ");
		WriteReturnedColumns(writer, update.Returned);
	}

	/// <inheritdoc/>
	/// <remarks>SQLite has one writer at a time: a write transaction already excludes the others, so nothing is written.</remarks>
	public override void WriteRowLock(SqlWriter writer, SqlRowLockPosition position) => ArgumentNullException.ThrowIfNull(writer);

	/// <inheritdoc/>
	/// <remarks>The text form Microsoft.Data.Sqlite stores a <see cref="DateTime"/> in, to the millisecond and without
	/// trailing fractional zeros (<c>2024-01-08 00:00:00</c>, <c>2024-01-08 00:00:00.5</c>), so it compares as a date with
	/// stored values and parameters.</remarks>
	public override void WriteUtcNow(SqlWriter writer)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("rtrim(rtrim(strftime('%Y-%m-%d %H:%M:%f', 'now'), '0'), '.')");
	}

	/// <inheritdoc/>
	/// <remarks>
	/// SQLite's <c>LIKE</c> ignores ASCII case, so it serves the case-insensitive tests only. The default collation is
	/// binary, like <c>=</c>: the case-sensitive tests compare with <c>instr</c> and <c>substr</c> over the raw value.
	/// </remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (IsCaseInsensitive(comparison))
		{
			writer.Write('(').Write(operand).Write(" LIKE ").Write(pattern).Write(" ESCAPE '\\')");
			return;
		}

		_ = kind switch
		{
			SqlLikeKind.StartsWith => writer.Write("(substr(").Write(operand).Write(", 1, length(").Write(value).Write(")) = ").Write(value).Write(')'),
			SqlLikeKind.EndsWith => writer.Write("(length(").Write(value).Write(") = 0 OR substr(").Write(operand).Write(", -length(").Write(value).Write(")) = ").Write(value).Write(')'),
			_ => writer.Write("(instr(").Write(operand).Write(", ").Write(value).Write(") > 0)"),
		};
	}

	/// <inheritdoc/>
	/// <remarks>The primary result code Microsoft.Data.Sqlite writes in its message: <c>SQLite Error 5: 'database is locked'.</c></remarks>
	public override string? GetErrorCode(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		const string Prefix = "SQLite Error ";
		string message = exception.Message;
		if (!message.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return null;
		}

		int end = Prefix.Length;
		while (end < message.Length && char.IsAsciiDigit(message[end]))
		{
			end++;
		}

		return end > Prefix.Length ? message[Prefix.Length..end] : null;
	}

	/// <inheritdoc/>
	/// <remarks>SQLITE_BUSY (5) and SQLITE_LOCKED (6): another connection holds the database.</remarks>
	public override bool IsTransient(Common.DbException exception) => GetErrorCode(exception) is "5" or "6";

	/// <inheritdoc/>
	/// <remarks>A busy or locked database refuses the statement before it changes anything.</remarks>
	public override bool IsTransientWithoutEffect(Common.DbException exception) => GetErrorCode(exception) is "5" or "6";

	/// <inheritdoc/>
	/// <remarks>SQLite 3.24 and later: <c>INSERT … ON CONFLICT (key) DO UPDATE</c>; a column named alone is the existing row's,
	/// <c>EXCLUDED</c> the new one's. One statement cannot hold two rows with one key.</remarks>
	public override void WriteUpsert(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		writer.Write("INSERT INTO ").Write(upsert.Table).Write(" (");
		WriteList(writer, upsert.Columns, prefix: null);
		writer.Write(") VALUES ");
		WriteList(writer, upsert.Rows, prefix: null);
		writer.Write(" ON CONFLICT (");
		WriteList(writer, upsert.KeyColumns, prefix: null);
		if (!upsert.Updates)
		{
			writer.Write(") DO NOTHING");
			return;
		}

		writer.Write(") DO UPDATE SET ");
		WriteUpdates(writer, upsert, target: null, newRow: "EXCLUDED.", oldRow: null);
	}
}
