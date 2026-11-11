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
/// The PostgreSQL dialect: double-quoted identifiers, <c>LIMIT … OFFSET</c> paging, <c>TRUE</c>/<c>FALSE</c> literals,
/// <c>ILIKE</c>, and arrays (<c>= ANY(@p)</c>) for large sets. Derive from it to adjust PostgreSQL's SQL; the shared
/// instance is <see cref="SqlDialectDefinition.PostgreSql"/>.
/// </summary>
public class PostgreSqlDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.PostgreSql;

	/// <inheritdoc/>
	public override string ParameterPrefix => "@";

	/// <inheritdoc/>
	public override string LimitKeyword => "LIMIT";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => false;

	/// <inheritdoc/>
	public override string TrueLiteral => "TRUE";

	/// <inheritdoc/>
	public override string FalseLiteral => "FALSE";

	/// <inheritdoc/>
	/// <remarks>PostgreSQL has no documented IN-list ceiling; this bounds statement size and planning cost.</remarks>
	public override int MaxInClauseValues => 10000;

	/// <inheritdoc/>
	public override int MaxSavepointNameLength => 63;

	/// <inheritdoc/>
	internal override bool DefersSavepoints => true;

	/// <inheritdoc/>
	public override int MaxParametersPerCommand => 65535;

	/// <inheritdoc/>
	public override int MaxRowsPerInsert => int.MaxValue;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '"', '"');

	/// <inheritdoc/>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (take is SqlFragment fetch)
		{
			writer.Write(" LIMIT ").Write(fetch);
		}

		if (skip is SqlFragment offset && !offset.IsLiteralZero)
		{
			writer.Write(" OFFSET ").Write(offset);
		}
	}

	/// <inheritdoc/>
	/// <remarks>PostgreSQL spells exclusive-or <c>#</c>.</remarks>
	public override void WriteBitwise(SqlWriter writer, SqlBitwiseKind kind, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (kind == SqlBitwiseKind.ExclusiveOr)
		{
			writer.Write('(').Write(left).Write(" # ").Write(right).Write(')');
			return;
		}

		base.WriteBitwise(writer, kind, left, right);
	}

	/// <inheritdoc/>
	/// <remarks>PostgreSQL's <c>LOG</c> is base 10: the natural logarithm is <c>LN</c>.</remarks>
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
		writer.Write("SUBSTRING(").Write(operand).Write(" FROM ").Write(oneBasedStart);
		if (length is SqlFragment count)
		{
			writer.Write(" FOR ").Write(count);
		}

		writer.Write(')');
	}

	/// <inheritdoc/>
	public override void WriteIndexOf(SqlWriter writer, SqlFragment operand, SqlFragment search)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(STRPOS(").Write(operand).Write(", ").Write(search).Write(") - 1)");
	}

	/// <inheritdoc/>
	public override void WriteTrim(SqlWriter writer, SqlTrimKind kind, SqlFragment operand, SqlFragment? characters, int count)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (kind == SqlTrimKind.Both)
		{
			writer.Write("BTRIM(").Write(operand);
			if (characters is SqlFragment set)
			{
				writer.Write(", ").Write(set);
			}

			writer.Write(')');
			return;
		}

		base.WriteTrim(writer, kind, operand, characters, count);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <c>EXTRACT(MILLISECONDS)</c> is seconds × 1000 plus the fraction, and <c>EXTRACT(SECOND)</c> keeps the fraction and
	/// rounds when cast: both are truncated to C#'s <see cref="DateTime.Millisecond"/> (0-999) and <see cref="DateTime.Second"/>.
	/// </remarks>
	public override void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		switch (part)
		{
			case SqlDatePart.Millisecond:
				writer.Write("(CAST(FLOOR(EXTRACT(MILLISECONDS FROM ").Write(operand).Write(")) AS integer) % 1000)");
				return;
			case SqlDatePart.Second:
				writer.Write("CAST(FLOOR(EXTRACT(SECOND FROM ").Write(operand).Write(")) AS integer)");
				return;
		}

		string field = part switch
		{
			SqlDatePart.DayOfYear => "DOY",
			SqlDatePart.DayOfWeek => "DOW",
			_ => part.ToString().ToUpperInvariant(),
		};
		writer.Write("CAST(EXTRACT(").Write(field).Write(" FROM ").Write(operand).Write(") AS integer)");
	}

	/// <inheritdoc/>
	public override void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("DATE_TRUNC('day', ").Write(operand).Write(')');
	}

	/// <inheritdoc/>
	/// <remarks><c>make_interval</c> has no milliseconds parameter: milliseconds are scaled into fractional seconds.</remarks>
	public override void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		string field = interval switch
		{
			SqlDateInterval.Year => "years",
			SqlDateInterval.Month => "months",
			SqlDateInterval.Day => "days",
			SqlDateInterval.Hour => "hours",
			SqlDateInterval.Minute => "mins",
			SqlDateInterval.Second => "secs",
			SqlDateInterval.Millisecond => "secs",
			_ => throw new NotSupportedException($"Date interval '{interval}' is not supported."),
		};

		writer.Write('(').Write(operand).Write(" + make_interval(").Write(field).Write(" => ");
		if (interval == SqlDateInterval.Millisecond)
		{
			writer.Write('(').Write(amount).Write(") / 1000.0");
		}
		else
		{
			writer.Write(amount);
		}

		writer.Write("))");
	}

	/// <inheritdoc/>
	/// <remarks>PostgreSQL returns the columns with <c>RETURNING</c>.</remarks>
	public override void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(insert);
		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns).Write(" VALUES ").Write(insert.Values).Write(" RETURNING ");
		WriteReturnedColumns(writer, insert.Returned);
	}

	/// <inheritdoc/>
	/// <remarks>PostgreSQL returns the columns with <c>RETURNING</c>.</remarks>
	public override void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(update);
		writer.Write("UPDATE ").Write(update.Table).Write(" SET ").Write(update.SetClause).Write(" WHERE ").Write(update.WhereClause).Write(" RETURNING ");
		WriteReturnedColumns(writer, update.Returned);
	}

	/// <inheritdoc/>
	/// <remarks><c>statement_timestamp()</c> is the time the statement started, not the transaction's start (<c>now()</c>):
	/// a lease written late in a long transaction is not already expired. It is a <c>timestamptz</c>, an absolute instant:
	/// compared with a <c>timestamptz</c> column it needs no time zone. A <c>timestamp</c> (without time zone) column would be
	/// compared through the session's <c>TimeZone</c>.</remarks>
	public override void WriteUtcNow(SqlWriter writer)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("statement_timestamp()");
	}

	/// <inheritdoc/>
	/// <remarks>A case-insensitive comparison uses <c>ILIKE</c>.</remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write('(').Write(operand).Write(IsCaseInsensitive(comparison) ? " ILIKE " : " LIKE ").Write(pattern).Write(')');
	}

	/// <inheritdoc/>
	/// <remarks>
	/// A set bound through <see cref="SqlFunctions.InArray{T}"/>, or reaching
	/// <see cref="DataSqlBuilderOptions.CollectionParameterThreshold"/>, becomes one array parameter (<c>= ANY(@p)</c>): an
	/// array is a wire-level construct in PostgreSQL, so it needs no schema object.
	/// </remarks>
	public override void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet values, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(options);

		bool useArray = values.RequireProviderBinding
			|| (options.UseCollectionParameters && values.Values.Count >= options.CollectionParameterThreshold);
		if (!useArray)
		{
			writer.WriteInLists(column, values, InClauseBatchSize(options));
			return;
		}

		writer.Write('(').Write(column).Write(" = ANY(")
			.WriteParameter(name => new SqlParameter
			{
				Name = name,
				Kind = SqlParameterKind.Array,
				ElementType = values.ElementType,
				Values = values.Values,
			})
			.Write("))");
	}

	/// <inheritdoc/>
	/// <remarks>By the SQLSTATE Npgsql reports: a serialization failure (40001), a deadlock (40P01), a connection exception
	/// (class 08), and an administrator or crash shutdown (57P01-57P03).</remarks>
	public override bool IsTransient(Common.DbException exception) =>
		GetErrorCode(exception) is { } code
		&& (code is "40001" or "40P01" or "57P01" or "57P02" or "57P03" || code.StartsWith("08", StringComparison.Ordinal));

	/// <inheritdoc/>
	/// <remarks>A serialization failure (40001) and a deadlock (40P01) are rolled back; a server that cannot accept connections
	/// yet (57P03) never ran the statement.</remarks>
	public override bool IsTransientWithoutEffect(Common.DbException exception) =>
		GetErrorCode(exception) is "40001" or "40P01" or "57P03";

	/// <inheritdoc/>
	/// <remarks><c>INSERT … ON CONFLICT (key) DO UPDATE</c>: the existing row is read through the table's alias, the new one
	/// through <c>EXCLUDED</c>. One statement cannot hold two rows with one key.</remarks>
	public override void WriteUpsert(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		writer.Write("INSERT INTO ").Write(upsert.Table).Write(" AS t0 (");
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
		WriteUpdates(writer, upsert, target: null, newRow: "EXCLUDED.", oldRow: "t0.");
	}
}
