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
/// The Oracle dialect (12c and later): double-quoted identifiers, <c>:</c> parameters, <c>OFFSET … FETCH</c> paging,
/// <c>FROM DUAL</c>, <c>INSERT ALL</c> batches, and the empty string read as NULL. Derive from it to adjust Oracle's SQL;
/// the shared instance is <see cref="SqlDialectDefinition.Oracle"/>.
/// </summary>
public class OracleDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.Oracle;

	/// <inheritdoc/>
	public override string ParameterPrefix => ":";

	/// <inheritdoc/>
	public override string LimitKeyword => "FETCH FIRST";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => false;

	/// <inheritdoc/>
	/// <remarks>Oracle rejects an <c>IN</c> list of more than 1000 values (ORA-01795).</remarks>
	public override int MaxInClauseValues => 1000;

	/// <inheritdoc/>
	public override int MaxSavepointNameLength => 128;

	/// <inheritdoc/>
	public override string PingCommandText => "SELECT 1 FROM DUAL";

	/// <inheritdoc/>
	/// <remarks>Oracle limits one <c>IN</c> list (ORA-01795), which the dialect splits, not the command.</remarks>
	public override int MaxParametersPerCommand => 65535;

	/// <inheritdoc/>
	/// <remarks>Each row of an Oracle batch is a <c>SELECT … FROM DUAL</c>: the statement stays a size the parser handles.</remarks>
	public override int MaxRowsPerInsert => 1000;

	/// <inheritdoc/>
	public override string ExistsFromClause => " FROM DUAL";

	/// <inheritdoc/>
	public override bool EmptyStringIsNull => true;

	/// <inheritdoc />
	public override bool BindsParametersByPosition => true;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '"', '"');

	/// <inheritdoc/>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (skip is SqlFragment offset && !offset.IsLiteralZero)
		{
			writer.Write(" OFFSET ").Write(offset).Write(" ROWS");
		}
		else if (take is not null)
		{
			writer.Write(" OFFSET 0 ROWS");
		}

		if (take is SqlFragment fetch)
		{
			writer.Write(" FETCH NEXT ").Write(fetch).Write(" ROWS ONLY");
		}
	}

	/// <inheritdoc/>
	/// <remarks>Oracle has no bitwise operators: <c>BITAND</c>, <c>BITXOR</c>, and OR as <c>a + b - BITAND(a, b)</c>.</remarks>
	public override void WriteBitwise(SqlWriter writer, SqlBitwiseKind kind, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		_ = kind switch
		{
			SqlBitwiseKind.And => writer.Write("BITAND(").Write(left).Write(", ").Write(right).Write(')'),
			SqlBitwiseKind.Or => writer.Write('(').Write(left).Write(" + ").Write(right).Write(" - BITAND(").Write(left).Write(", ").Write(right).Write("))"),
			_ => writer.Write("BITXOR(").Write(left).Write(", ").Write(right).Write(')'),
		};
	}

	/// <inheritdoc/>
	/// <remarks><c>||</c> treats NULL as the empty string on Oracle, as C# does.</remarks>
	public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write('(').Write(left).Write(" || ").Write(right).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteModulo(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("MOD(").Write(left).Write(", ").Write(right).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteMathFunction(SqlWriter writer, string methodName, IReadOnlyList<SqlFragment> arguments)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(arguments);
		switch (methodName)
		{
			case "Ceiling":
				writer.Write("CEIL(").Write(arguments[0]).Write(')');
				return;
			case "Log":
				writer.Write("LN(").Write(arguments[0]).Write(')');
				return;
			case "Log10":
				writer.Write("LOG(10, ").Write(arguments[0]).Write(')');
				return;
			default:
				base.WriteMathFunction(writer, methodName, arguments);
				return;
		}
	}

	/// <inheritdoc/>
	public override void WriteLength(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		// LENGTH('') is NULL on Oracle, where '' is NULL; C# gives 0.
		writer.Write("COALESCE(LENGTH(").Write(operand).Write("), 0)");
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
		if (kind != SqlTrimKind.Both)
		{
			base.WriteTrim(writer, kind, operand, characters, count);
			return;
		}

		if (characters is SqlFragment set)
		{
			writer.Write("LTRIM(RTRIM(").Write(operand).Write(", ").Write(set).Write("), ").Write(set).Write(')');
		}
		else
		{
			writer.Write("TRIM(").Write(operand).Write(')');
		}
	}

	/// <inheritdoc/>
	/// <remarks>A <c>DATE</c> has no time fields for <c>EXTRACT</c>: time parts are read from a <c>TIMESTAMP</c> cast.</remarks>
	public override void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		(string open, string close) = part switch
		{
			SqlDatePart.Year => ("EXTRACT(YEAR FROM ", ")"),
			SqlDatePart.Month => ("EXTRACT(MONTH FROM ", ")"),
			SqlDatePart.Day => ("EXTRACT(DAY FROM ", ")"),
			SqlDatePart.Hour => ("EXTRACT(HOUR FROM CAST(", " AS TIMESTAMP))"),
			SqlDatePart.Minute => ("EXTRACT(MINUTE FROM CAST(", " AS TIMESTAMP))"),
			SqlDatePart.Second => ("FLOOR(EXTRACT(SECOND FROM CAST(", " AS TIMESTAMP)))"),
			SqlDatePart.Millisecond => ("FLOOR(MOD(EXTRACT(SECOND FROM CAST(", " AS TIMESTAMP)), 1) * 1000)"),
			SqlDatePart.DayOfYear => ("TO_NUMBER(TO_CHAR(", ", 'DDD'))"),
			// MOD keeps the dividend's sign: a date before 1970-01-04 (a Sunday) is brought back into 0..6.
			SqlDatePart.DayOfWeek => ("MOD(MOD(TRUNC(", ") - DATE '1970-01-04', 7) + 7, 7)"),
			SqlDatePart.Quarter => ("TO_NUMBER(TO_CHAR(", ", 'Q'))"),
			_ => throw new NotSupportedException($"Date part '{part}' is not supported."),
		};
		writer.Write(open).Write(operand).Write(close);
	}

	/// <inheritdoc/>
	public override void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("TRUNC(").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	public override void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		switch (interval)
		{
			case SqlDateInterval.Year:
				writer.Write("ADD_MONTHS(").Write(operand).Write(", (").Write(amount).Write(") * 12)");
				return;
			case SqlDateInterval.Month:
				writer.Write("ADD_MONTHS(").Write(operand).Write(", ").Write(amount).Write(')');
				return;
			case SqlDateInterval.Millisecond:
				writer.Write('(').Write(operand).Write(" + NUMTODSINTERVAL((").Write(amount).Write(") / 1000.0, 'SECOND'))");
				return;
		}

		string unit = interval switch
		{
			SqlDateInterval.Day => "DAY",
			SqlDateInterval.Hour => "HOUR",
			SqlDateInterval.Minute => "MINUTE",
			SqlDateInterval.Second => "SECOND",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported."),
		};
		writer.Write('(').Write(operand).Write(" + NUMTODSINTERVAL(").Write(amount).Write(", '").Write(unit).Write("'))");
	}

	/// <inheritdoc/>
	/// <remarks>Oracle returns the columns into output parameters: <c>RETURNING … INTO :p4, :p5</c>.</remarks>
	public override void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(insert);
		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns).Write(" VALUES ").Write(insert.Values);
		WriteReturningInto(writer, insert.Returned);
	}

	/// <inheritdoc/>
	/// <remarks>Oracle returns the columns into output parameters: <c>RETURNING … INTO :p4</c>.</remarks>
	public override void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(update);
		writer.Write("UPDATE ").Write(update.Table).Write(" SET ").Write(update.SetClause).Write(" WHERE ").Write(update.WhereClause);
		WriteReturningInto(writer, update.Returned);
	}

	private static void WriteReturningInto(SqlWriter writer, IReadOnlyList<SqlReturnedColumn> returned)
	{
		writer.Write(" RETURNING ");
		WriteReturnedColumns(writer, returned);
		writer.Write(" INTO ");
		for (int i = 0; i < returned.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			// ODP.NET needs the buffer size of a variable-length output parameter.
			Type type = returned[i].ClrType;
			int size = type == typeof(string) ? 32767 : type == typeof(byte[]) ? 2000 : 0;
			writer.WriteParameter(name => new SqlParameter { Name = name, Direction = ParameterDirection.Output, Type = type, Size = size });
		}
	}

	/// <inheritdoc/>
	/// <remarks>Oracle has no multi-row <c>VALUES</c> before 23ai: a batch is one <c>INSERT ALL</c>.</remarks>
	public override void WriteInsertBatch(SqlWriter writer, string table, string columns, IReadOnlyList<string> rows)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(rows);
		// INSERT ALL evaluates an identity column once for the whole statement, so every row would get the same key:
		// INSERT ... SELECT ... UNION ALL generates one per row. A row is "(values)": its parentheses are dropped.
		writer.Write("INSERT INTO ").Write(table).Write(' ').Write(columns);
		for (int i = 0; i < rows.Count; i++)
		{
			string row = rows[i];
			writer.Write(i == 0 ? " SELECT " : " UNION ALL SELECT ")
				.Write(row.Length > 1 && row[0] == '(' && row[^1] == ')' ? row[1..^1] : row)
				.Write(" FROM DUAL");
		}
	}

	/// <inheritdoc/>
	/// <remarks>Oracle merges rows selected from <c>DUAL</c>; the statement ends without a semicolon, which ODP.NET rejects.</remarks>
	public override void WriteUpsert(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		writer.Write("MERGE INTO ").Write(upsert.Table).Write(" target USING (");
		for (int row = 0; row < upsert.Rows.Count; row++)
		{
			writer.Write(row == 0 ? "SELECT " : " UNION ALL SELECT ");

			// A row is "(:p0, :p1)": every value is a parameter placeholder, so the list splits on its separators.
			string[] values = upsert.Rows[row][1..^1].Split(", ");
			for (int i = 0; i < values.Length; i++)
			{
				writer.Write(i > 0 ? ", " : string.Empty).Write(values[i]);
				if (row == 0)
				{
					writer.Write(' ').Write(upsert.Columns[i]);
				}
			}

			writer.Write(" FROM DUAL");
		}

		writer.Write(") source");
		WriteMergeClauses(writer, upsert);
	}

	/// <inheritdoc/>
	public override void WriteUtcNow(SqlWriter writer)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("SYS_EXTRACT_UTC(SYSTIMESTAMP)");
	}

	/// <inheritdoc/>
	/// <remarks>Oracle has no default <c>LIKE</c> escape character: <c>ESCAPE '\'</c> is written; case is folded with <c>UPPER</c>.</remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (IsCaseInsensitive(comparison))
		{
			writer.Write("(UPPER(").Write(operand).Write(") LIKE UPPER(").Write(pattern).Write(") ESCAPE '\\')");
		}
		else
		{
			writer.Write('(').Write(operand).Write(" LIKE ").Write(pattern).Write(" ESCAPE '\\')");
		}
	}

	/// <inheritdoc/>
	/// <remarks>The <c>ORA-nnnnn</c> code ODP.NET writes in its message.</remarks>
	public override string? GetErrorCode(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		string message = exception.Message;
		int start = message.IndexOf("ORA-", StringComparison.Ordinal);
		if (start < 0)
		{
			return null;
		}

		int end = start + 4;
		while (end < message.Length && char.IsAsciiDigit(message[end]))
		{
			end++;
		}

		return end > start + 4 ? message[start..end] : null;
	}

	/// <inheritdoc/>
	/// <remarks>A deadlock (ORA-00060), a serialization failure (ORA-08177), a lost connection (ORA-03113, ORA-03114) and no
	/// listener (ORA-12541).</remarks>
	public override bool IsTransient(Common.DbException exception) =>
		GetErrorCode(exception) is "ORA-00060" or "ORA-08177" or "ORA-03113" or "ORA-03114" or "ORA-12541";

	/// <inheritdoc/>
	/// <remarks>A deadlock (ORA-00060) and a serialization failure (ORA-08177) roll the statement back.</remarks>
	public override bool IsTransientWithoutEffect(Common.DbException exception) =>
		GetErrorCode(exception) is "ORA-00060" or "ORA-08177";
}
