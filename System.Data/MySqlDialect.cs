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
using System.Globalization;

namespace System.Data;

/// <summary>
/// The MySQL dialect: backtick identifiers, <c>LIMIT … OFFSET</c> paging, backslash-escaping string literals. Derive from
/// it to adjust MySQL's SQL; the shared instance is <see cref="SqlDialectDefinition.MySql"/>.
/// </summary>
public class MySqlDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.MySql;

	/// <inheritdoc/>
	public override string ParameterPrefix => "@";

	/// <inheritdoc/>
	public override string LimitKeyword => "LIMIT";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => false;

	/// <inheritdoc/>
	/// <remarks>MySQL has no documented IN-list ceiling; this bounds statement size (max_allowed_packet).</remarks>
	public override int MaxInClauseValues => 10000;

	/// <inheritdoc/>
	public override int MaxSavepointNameLength => 64;

	/// <inheritdoc/>
	public override int MaxParametersPerCommand => 65535;

	/// <inheritdoc/>
	public override int MaxRowsPerInsert => int.MaxValue;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '`', '`');

	/// <inheritdoc/>
	/// <remarks>MySQL requires <c>LIMIT</c> with <c>OFFSET</c>: an offset alone gets the largest possible limit.</remarks>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (take is null && skip is null)
		{
			return;
		}

		if (take is SqlFragment fetch)
		{
			writer.Write(" LIMIT ").Write(fetch);
		}
		else
		{
			writer.Write(" LIMIT 18446744073709551615");
		}

		if (skip is SqlFragment offset && !offset.IsLiteralZero)
		{
			writer.Write(" OFFSET ").Write(offset);
		}
	}

	/// <inheritdoc/>
	/// <remarks><c>CONCAT</c> returns NULL when any argument is NULL on MySQL; <c>CONCAT_WS</c> skips NULL arguments.</remarks>
	public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CONCAT_WS('', ").Write(left).Write(", ").Write(right).Write(')');
	}

	/// <inheritdoc/>
	/// <remarks><c>CHAR_LENGTH</c> counts characters; <c>LENGTH</c> counts bytes.</remarks>
	public override void WriteLength(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CHAR_LENGTH(").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteIndexOf(SqlWriter writer, SqlFragment operand, SqlFragment search)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(LOCATE(").Write(search).Write(", ").Write(operand).Write(") - 1)");
	}

	/// <inheritdoc/>
	/// <remarks>MySQL trims one character, not a set of characters: a set throws <see cref="NotSupportedException"/>.</remarks>
	public override void WriteTrim(SqlWriter writer, SqlTrimKind kind, SqlFragment operand, SqlFragment? characters, int count)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (characters is not SqlFragment set)
		{
			if (kind == SqlTrimKind.Both)
			{
				writer.Write("TRIM(").Write(operand).Write(')');
				return;
			}

			base.WriteTrim(writer, kind, operand, characters, count);
			return;
		}

		if (count != 1)
		{
			throw new NotSupportedException("MySQL trims a single character only: trimming a set of characters has no exact translation.");
		}

		string side = kind switch
		{
			SqlTrimKind.Start => "LEADING",
			SqlTrimKind.End => "TRAILING",
			_ => "BOTH",
		};
		writer.Write("TRIM(").Write(side).Write(' ').Write(set).Write(" FROM ").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	/// <remarks>MySQL string literals treat the backslash as an escape character: it is doubled as well as the quote.</remarks>
	public override string EscapeStringLiteral(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal);
	}

	/// <inheritdoc/>
	public override void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		(string open, string close) = part switch
		{
			SqlDatePart.Year => ("YEAR(", ")"),
			SqlDatePart.Month => ("MONTH(", ")"),
			SqlDatePart.Day => ("DAYOFMONTH(", ")"),
			SqlDatePart.Hour => ("HOUR(", ")"),
			SqlDatePart.Minute => ("MINUTE(", ")"),
			SqlDatePart.Second => ("SECOND(", ")"),
			SqlDatePart.Millisecond => ("(MICROSECOND(", ") DIV 1000)"),
			SqlDatePart.DayOfYear => ("DAYOFYEAR(", ")"),
			SqlDatePart.DayOfWeek => ("(DAYOFWEEK(", ") - 1)"),
			SqlDatePart.Quarter => ("QUARTER(", ")"),
			_ => throw new NotSupportedException($"Date part '{part}' is not supported."),
		};
		writer.Write(open).Write(operand).Write(close);
	}

	/// <inheritdoc/>
	public override void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("DATE(").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		string unit = interval switch
		{
			SqlDateInterval.Year => "YEAR",
			SqlDateInterval.Month => "MONTH",
			SqlDateInterval.Day => "DAY",
			SqlDateInterval.Hour => "HOUR",
			SqlDateInterval.Minute => "MINUTE",
			SqlDateInterval.Second => "SECOND",
			SqlDateInterval.Millisecond => "MICROSECOND",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported."),
		};

		writer.Write("DATE_ADD(").Write(operand).Write(", INTERVAL ");
		if (interval == SqlDateInterval.Millisecond)
		{
			writer.Write('(').Write(amount).Write(") * 1000");
		}
		else
		{
			writer.Write(amount);
		}

		writer.Write(' ').Write(unit).Write(')');
	}

	/// <inheritdoc/>
	public override bool SelectsInsertedRowByKey => true;

	/// <inheritdoc/>
	/// <remarks>
	/// MySQL has no <c>RETURNING</c>: a second statement selects the columns, by <c>LAST_INSERT_ID()</c> when the record has
	/// an identity, else by the key the entity holds.
	/// </remarks>
	public override void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(insert);
		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns).Write(" VALUES ").Write(insert.Values).Write("; SELECT ");
		WriteReturnedColumns(writer, insert.Returned);
		writer.Write(" FROM ").Write(insert.Table).Write(" WHERE ");
		_ = insert.IdentityColumn is null
			? writer.Write(insert.KeyCondition)
			: writer.Write(insert.IdentityColumn).Write(" = LAST_INSERT_ID()");
	}

	/// <inheritdoc/>
	/// <remarks>
	/// MySQL has no <c>RETURNING</c>: a second statement selects the columns by the key, and only when the UPDATE matched its
	/// row (<c>ROW_COUNT() &gt; 0</c>), so a stale entity reads no row.
	/// </remarks>
	public override void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(update);
		writer.Write("UPDATE ").Write(update.Table).Write(" SET ").Write(update.SetClause).Write(" WHERE ").Write(update.WhereClause).Write("; SELECT ");
		WriteReturnedColumns(writer, update.Returned);
		writer.Write(" FROM ").Write(update.Table).Write(" WHERE ").Write(update.KeyCondition).Write(" AND ROW_COUNT() > 0");
	}

	/// <inheritdoc/>
	public override void WriteUtcNow(SqlWriter writer)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("UTC_TIMESTAMP(6)");
	}

	/// <inheritdoc/>
	/// <remarks>An ordinal comparison uses a binary collation: the column's own collation may ignore case or accents.</remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (comparison == StringComparison.Ordinal)
		{
			writer.Write('(').Write(operand).Write(" COLLATE utf8mb4_bin LIKE ").Write(pattern).Write(')');
			return;
		}

		base.WriteLike(writer, kind, comparison, operand, pattern, value);
	}

	/// <inheritdoc/>
	/// <remarks>MySqlConnector writes the error number in the exception's <c>Server Error Code</c> data entry.</remarks>
	public override string? GetErrorCode(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return exception.Data["Server Error Code"] is { } number ? Convert.ToString(number, CultureInfo.InvariantCulture) : null;
	}

	/// <inheritdoc/>
	/// <remarks>A deadlock (1213), a lock wait timeout (1205), a server gone away (2006) and a connection lost during a query (2013).</remarks>
	public override bool IsTransient(Common.DbException exception) => GetErrorCode(exception) is "1213" or "1205" or "2006" or "2013";

	/// <inheritdoc/>
	/// <remarks>A deadlock (1213) and a lock wait timeout (1205) roll the statement back.</remarks>
	public override bool IsTransientWithoutEffect(Common.DbException exception) => GetErrorCode(exception) is "1213" or "1205";

	/// <inheritdoc/>
	/// <remarks>MySQL 8.0.19 and later: <c>INSERT … AS new_row ON DUPLICATE KEY UPDATE</c>. MySQL matches every unique key of
	/// the table, not only the conflict key, and reports an updated row as two affected rows. The existing row is read through
	/// the table's name: a bare column is ambiguous with the column of <c>new_row</c>.</remarks>
	public override void WriteUpsert(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		writer.Write("INSERT INTO ").Write(upsert.Table).Write(" (");
		WriteList(writer, upsert.Columns, prefix: null);
		writer.Write(") VALUES ");
		WriteList(writer, upsert.Rows, prefix: null);
		writer.Write(" AS new_row ON DUPLICATE KEY UPDATE ");
		if (!upsert.Updates)
		{
			// MySQL has no DO NOTHING: assigning a key to itself changes nothing.
			writer.Write(upsert.KeyColumns[0]).Write(" = ").Write(upsert.Table).Write('.').Write(upsert.KeyColumns[0]);
			return;
		}

		WriteUpdates(writer, upsert, target: null, newRow: "new_row.", oldRow: upsert.Table + ".");
	}
}
