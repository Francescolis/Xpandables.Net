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
/// Describes a SQL dialect to <see cref="DataSqlBuilder"/>: its data (parameter prefix, limits, literals) and a small set
/// of hooks that write the constructs dialects spell differently. The builder owns every translation rule; a definition
/// only says how its database writes them.
/// </summary>
/// <remarks>
/// <para>Adjust a dialect by deriving from its built-in definition (<see cref="SqlServerDialect"/>,
/// <see cref="PostgreSqlDialect"/>, <see cref="MySqlDialect"/>, <see cref="OracleDialect"/>, <see cref="SqliteDialect"/>)
/// and overriding what differs, then pass it to <see cref="DataSqlBuilder(SqlDialectDefinition, DataSqlBuilderOptions?)"/>.</para>
/// <para>A definition must be stateless: one instance is shared by every statement, on every thread.</para>
/// <para>A hook receives its operands as <see cref="SqlFragment"/>s and writes them with <see cref="SqlWriter.Write(SqlFragment)"/>.</para>
/// </remarks>
public abstract class SqlDialectDefinition
{
	/// <summary>Gets the shared SQL Server definition.</summary>
	public static SqlDialectDefinition SqlServer { get; } = new SqlServerDialect();

	/// <summary>Gets the shared PostgreSQL definition.</summary>
	public static SqlDialectDefinition PostgreSql { get; } = new PostgreSqlDialect();

	/// <summary>Gets the shared MySQL definition.</summary>
	public static SqlDialectDefinition MySql { get; } = new MySqlDialect();

	/// <summary>Gets the shared Oracle definition.</summary>
	public static SqlDialectDefinition Oracle { get; } = new OracleDialect();

	/// <summary>Gets the shared SQLite definition.</summary>
	public static SqlDialectDefinition Sqlite { get; } = new SqliteDialect();

	/// <summary>Gets which dialect this is: it selects the provider's parameter types.</summary>
	public abstract SqlDialect Dialect { get; }

	/// <summary>Gets the parameter prefix: <c>@</c> or <c>:</c>.</summary>
	public abstract string ParameterPrefix { get; }

	/// <summary>Gets the SQL keyword of a row limit written before the columns (<c>TOP</c>), used when <see cref="LimitBeforeColumns"/> is true.</summary>
	public abstract string LimitKeyword { get; }

	/// <summary>Gets whether a row limit without an offset is written before the columns (SQL Server <c>TOP</c>).</summary>
	public abstract bool LimitBeforeColumns { get; }

	/// <summary>Gets the most parameters one command may carry: a statement carries fewer (SQL Server counts its text as one), a batch insert is split to stay below, and building a statement that would not throws <see cref="InvalidOperationException"/>. Default: SQL Server's 2100.</summary>
	public virtual int MaxParametersPerCommand => 2100;

	/// <summary>Gets the most rows one multi-row <c>INSERT … VALUES</c> may carry. Default: SQL Server's 1000.</summary>
	public virtual int MaxRowsPerInsert => 1000;

	/// <summary>
	/// Gets the most values in one <c>IN</c> list before the test is split into <c>OR</c>-ed lists. It bounds one list, not
	/// the parameters of the command. Default: 1000.
	/// </summary>
	public virtual int MaxInClauseValues => 1000;

	/// <summary>Gets the literal of a true boolean. Default: <c>1</c>.</summary>
	public virtual string TrueLiteral => "1";

	/// <summary>Gets the literal of a false boolean. Default: <c>0</c>.</summary>
	public virtual string FalseLiteral => "0";

	/// <summary>Gets the clause a SELECT without a table needs (Oracle before 23ai: <c> FROM DUAL</c>). Default: none.</summary>
	public virtual string ExistsFromClause => string.Empty;

	/// <summary>Gets whether <c>RIGHT</c> and <c>FULL</c> joins exist. When false (SQLite), such a join throws <see cref="NotSupportedException"/>.</summary>
	public virtual bool SupportsRightAndFullJoins => true;

	/// <summary>
	/// Gets whether the empty string is NULL (Oracle). When true, the builder writes comparisons with <c>""</c> as
	/// <c>IS NULL</c> tests so that the result is the one C# gives.
	/// </summary>
	public virtual bool EmptyStringIsNull => false;

	/// <summary>
	/// Gets whether the provider binds parameters by position (ODP.NET without <c>BindByName</c>): a placeholder is then
	/// never written twice, a repeated fragment gets parameters of its own.
	/// </summary>
	public virtual bool BindsParametersByPosition => false;

	/// <summary>Gets the longest savepoint name the database accepts.</summary>
	public virtual int MaxSavepointNameLength => int.MaxValue;

	/// <summary>Gets the statement the health check runs to know the database answers. Default: <c>SELECT 1</c>.</summary>
	public virtual string PingCommandText => "SELECT 1";

	/// <summary>
	/// Gets whether a connection opened with <paramref name="connectionString"/> must stay open as long as its scope: a
	/// database that lives only with its connection (an in-memory or temporary one) would be lost if the scope gave the connection back
	/// between commands. Such a scope behaves as <see cref="DataConnectionRelease.OnDispose"/>. <see langword="false"/> by default.
	/// </summary>
	/// <param name="connectionString">The connection's connection string, or <see langword="null"/>.</param>
	/// <returns><see langword="true"/> when the connection must not be closed before the scope is disposed.</returns>
	public virtual bool KeepsConnectionOpen(string? connectionString) => false;

	/// <summary>Gets whether a savepoint and its release are sent with the next command (<c>SAVEPOINT x; ...</c>) instead
	/// of a round trip each: the provider runs several statements in one command and counts only the rows of the last.</summary>
	internal virtual bool DefersSavepoints => false;

	/// <summary>Gets the shared definition of <paramref name="dialect"/>.</summary>
	internal static SqlDialectDefinition Of(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => SqlServer,
		SqlDialect.PostgreSql => PostgreSql,
		SqlDialect.MySql => MySql,
		SqlDialect.Oracle => Oracle,
		_ => Sqlite,
	};

	/// <summary>Quotes an identifier, escaping any quote character inside it so that the name cannot end early.</summary>
	/// <param name="identifier">The unquoted identifier.</param>
	/// <returns>The quoted identifier.</returns>
	/// <remarks>A builder quotes each identifier once and reuses the result: it must depend on the identifier alone.</remarks>
	public abstract string QuoteIdentifier(string identifier);

	/// <summary>
	/// Quotes <paramref name="identifier"/> between <paramref name="open"/> and <paramref name="close"/>: quotes already
	/// around it are removed, and a <paramref name="close"/> inside it is doubled so that the name cannot end early.
	/// </summary>
	/// <param name="identifier">The identifier, quoted or not.</param>
	/// <param name="open">The opening quote character.</param>
	/// <param name="close">The closing quote character.</param>
	/// <returns>The quoted identifier.</returns>
	protected static string Quote(string identifier, char open, char close)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
		return $"{open}{identifier.Trim(open, close).Replace(new string(close, 1), new string(close, 2), StringComparison.Ordinal)}{close}";
	}

	/// <summary>Writes a table's name, qualified by its schema when it has one.</summary>
	/// <param name="schema">The table's schema (<c>[Table(Schema = …)]</c>), or <see langword="null"/>.</param>
	/// <param name="table">The table.</param>
	/// <returns>The quoted, qualified name.</returns>
	public virtual string QualifyTable(string? schema, string table) =>
		string.IsNullOrEmpty(schema) ? QuoteIdentifier(table) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";

	/// <summary>
	/// Writes the paging clause at the end of a SELECT. <paramref name="skip"/> and <paramref name="take"/> are a literal or,
	/// in a compiled query, a parameter; <see langword="null"/> when not set. A limit already written before the columns is
	/// not passed again.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="skip">The rows to skip.</param>
	/// <param name="take">The most rows to return.</param>
	/// <param name="hasOrderBy">Whether the statement has an <c>ORDER BY</c>, which some paging syntaxes require.</param>
	public abstract void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy);

	/// <summary>
	/// Gets whether <see cref="WriteInsertReturning"/> selects the inserted row again, by its identity or its key (MySQL,
	/// which has no <c>RETURNING</c>). A record with neither is then inserted without reading its generated columns back.
	/// </summary>
	public virtual bool SelectsInsertedRowByKey => false;

	/// <summary>
	/// Writes a single-row INSERT that returns the columns the database generates (<see cref="SqlInsertReturning.Returned"/>)
	/// in the same round trip: as the first row of a result set, or as output parameters in order. The default is SQL
	/// Server's <c>OUTPUT INSERTED</c>, and any other dialect must override it: returning generated columns has no portable
	/// form.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="insert">The parts of the INSERT.</param>
	/// <exception cref="NotSupportedException">The dialect is not SQL Server and does not override the hook.</exception>
	public virtual void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(insert);
		ThrowIfNotSqlServer(nameof(WriteInsertReturning));
		writer.Write("INSERT INTO ").Write(insert.Table).Write(' ').Write(insert.Columns).Write(" OUTPUT ");
		WriteReturnedColumns(writer, insert.Returned, "INSERTED.");
		writer.Write(" VALUES ").Write(insert.Values);
	}

	/// <summary>
	/// Writes an UPDATE of one entity by its key that returns the columns the database recomputes
	/// (<see cref="SqlUpdateReturning.Returned"/>) in the same round trip; no row (or no affected row, with output
	/// parameters) means the entity was modified or deleted. The default is SQL Server's <c>OUTPUT INSERTED</c>, and any other
	/// dialect must override it.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="update">The parts of the UPDATE.</param>
	/// <exception cref="NotSupportedException">The dialect is not SQL Server and does not override the hook.</exception>
	public virtual void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(update);
		ThrowIfNotSqlServer(nameof(WriteUpdateReturning));
		writer.Write("UPDATE ").Write(update.Table).Write(" SET ").Write(update.SetClause).Write(" OUTPUT ");
		WriteReturnedColumns(writer, update.Returned, "INSERTED.");
		writer.Write(" WHERE ").Write(update.WhereClause);
	}

	/// <summary>Writes the returned columns as a comma-separated list, each name after <paramref name="prefix"/>.</summary>
	/// <param name="writer">The statement.</param>
	/// <param name="columns">The returned columns.</param>
	/// <param name="prefix">The text before each name (<c>INSERTED.</c>), or <see langword="null"/>.</param>
	protected static void WriteReturnedColumns(SqlWriter writer, IReadOnlyList<SqlReturnedColumn> columns, string? prefix = null)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(columns);
		for (int i = 0; i < columns.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			if (prefix is not null)
			{
				writer.Write(prefix);
			}

			writer.Write(columns[i].Name);
		}
	}

	private void ThrowIfNotSqlServer(string hook)
	{
		if (Dialect is not SqlDialect.SqlServer)
		{
			throw new NotSupportedException(
				$"Reading generated columns back has no dialect-agnostic form. The {Dialect} definition must override {hook} with " +
				"the syntax that engine uses to return them (for example RETURNING, OUTPUT parameters, or a second SELECT).");
		}
	}

	/// <summary>Writes one statement inserting several rows. Default: a multi-row <c>VALUES</c>.</summary>
	/// <param name="writer">The statement.</param>
	/// <param name="table">The quoted table.</param>
	/// <param name="columns">The parenthesized column list.</param>
	/// <param name="rows">The parenthesized value list of each row.</param>
	public virtual void WriteInsertBatch(SqlWriter writer, string table, string columns, IReadOnlyList<string> rows)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(rows);
		writer.Write("INSERT INTO ").Write(table).Write(' ').Write(columns).Write(" VALUES ");
		for (int i = 0; i < rows.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			writer.Write(rows[i]);
		}
	}

	/// <summary>
	/// Writes an upsert: each row of <paramref name="upsert"/> is inserted, or updates the row with its key. The default is
	/// SQL Server's <c>MERGE … WITH (HOLDLOCK)</c> (without the hint two merges of one new key could both insert), and any
	/// other dialect must override it.
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="upsert">The parts of the upsert.</param>
	/// <exception cref="NotSupportedException">The dialect is not SQL Server and does not override the hook.</exception>
	public virtual void WriteUpsert(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		if (Dialect is not SqlDialect.SqlServer)
		{
			throw new NotSupportedException(
				$"An upsert has no dialect-agnostic form. The {Dialect} definition must override {nameof(WriteUpsert)} with the syntax that engine uses.");
		}

		writer.Write("MERGE INTO ").Write(upsert.Table).Write(" WITH (HOLDLOCK) AS target USING (VALUES ");
		WriteList(writer, upsert.Rows, prefix: null);
		writer.Write(") AS source (");
		WriteList(writer, upsert.Columns, prefix: null);
		writer.Write(')');
		WriteMergeClauses(writer, upsert);
		writer.Write(';');
	}

	/// <summary>Writes the <c>ON … WHEN MATCHED … WHEN NOT MATCHED …</c> clauses of a <c>MERGE</c> between <c>target</c> and <c>source</c>.</summary>
	private protected static void WriteMergeClauses(SqlWriter writer, SqlUpsert upsert)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		writer.Write(" ON (");
		for (int i = 0; i < upsert.KeyColumns.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(" AND ");
			}

			writer.Write("target.").Write(upsert.KeyColumns[i]).Write(" = source.").Write(upsert.KeyColumns[i]);
		}

		writer.Write(')');
		if (upsert.Updates)
		{
			writer.Write(" WHEN MATCHED THEN UPDATE SET ");
			WriteUpdates(writer, upsert, target: "target.", newRow: "source.", oldRow: "target.");
		}

		writer.Write(" WHEN NOT MATCHED THEN INSERT (");
		WriteList(writer, upsert.Columns, prefix: null);
		writer.Write(") VALUES (");
		WriteList(writer, upsert.Columns, prefix: "source.");
		writer.Write(')');
	}

	/// <summary>Writes the assignments of a matched row: each updated column from the new row, each version incremented.</summary>
	private protected static void WriteUpdates(SqlWriter writer, SqlUpsert upsert, string? target, string newRow, string? oldRow)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(upsert);
		bool any = false;
		foreach (string column in upsert.UpdateColumns)
		{
			writer.Write(any ? ", " : string.Empty).Write(target ?? string.Empty).Write(column).Write(" = ").Write(newRow).Write(column);
			any = true;
		}

		foreach (string column in upsert.VersionColumns)
		{
			writer.Write(any ? ", " : string.Empty).Write(target ?? string.Empty).Write(column).Write(" = ").Write(oldRow ?? string.Empty).Write(column).Write(" + 1");
			any = true;
		}
	}

	/// <summary>Writes the items separated by commas, each after <paramref name="prefix"/>.</summary>
	private protected static void WriteList(SqlWriter writer, IReadOnlyList<string> items, string? prefix)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(items);
		for (int i = 0; i < items.Count; i++)
		{
			writer.Write(i > 0 ? ", " : string.Empty).Write(prefix ?? string.Empty).Write(items[i]);
		}
	}

	/// <summary>
	/// Writes string concatenation. A NULL operand counts as the empty string, as in C#. Default: <c>CONCAT</c>, which
	/// ignores NULL arguments on SQL Server and PostgreSQL.
	/// </summary>
	public virtual void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CONCAT(").Write(left).Write(", ").Write(right).Write(')');
	}

	/// <summary>
	/// Writes the length of a string. Default: T-SQL <c>LEN</c>, which ignores trailing spaces (<c>LENGTH</c> and
	/// <c>CHAR_LENGTH</c> do not).
	/// </summary>
	public virtual void WriteLength(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("LEN(").Write(operand).Write(')');
	}

	/// <summary>
	/// Gets whether the lock of a row-locking read is a hint on a table (<see cref="SqlRowLockPosition.AfterTable"/>): a
	/// read over a source or subquery, which has no table to hint, is then refused. Default: <see langword="false"/>.
	/// </summary>
	public virtual bool RowLockNeedsTable => false;

	/// <summary>
	/// Writes the lock of a read that takes its rows for update and skips the rows another transaction has locked
	/// (<see cref="DataQueryBuilder{TData}.ForUpdateSkipLocked"/>). The builder calls the hook at both positions of a
	/// locking SELECT. Default: <c>FOR UPDATE SKIP LOCKED</c> at the end (PostgreSQL, MySQL 8, Oracle).
	/// </summary>
	/// <param name="writer">The statement.</param>
	/// <param name="position">Where the builder is writing.</param>
	public virtual void WriteRowLock(SqlWriter writer, SqlRowLockPosition position)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (position == SqlRowLockPosition.End)
		{
			writer.Write("\nFOR UPDATE SKIP LOCKED");
		}
	}

	/// <summary>Writes the database's current UTC time (<see cref="DataFunctions.UtcNow"/>). Default: SQL Server's <c>SYSUTCDATETIME()</c>.</summary>
	/// <param name="writer">The statement.</param>
	public virtual void WriteUtcNow(SqlWriter writer)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("SYSUTCDATETIME()");
	}

	/// <summary>Writes a substring. <paramref name="oneBasedStart"/> is already 1-based; a null <paramref name="length"/> means "to the end".</summary>
	public virtual void WriteSubstring(SqlWriter writer, SqlFragment operand, SqlFragment oneBasedStart, SqlFragment? length)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("SUBSTRING(").Write(operand).Write(", ").Write(oneBasedStart).Write(", ");
		if (length is SqlFragment count)
		{
			writer.Write(count);
		}
		else
		{
			WriteLength(writer, operand);
		}

		writer.Write(')');
	}

	/// <summary>
	/// Writes the 0-based index of <paramref name="search"/> in <paramref name="operand"/>, or <c>-1</c>. The operands come
	/// in logical order (haystack, needle): <c>CHARINDEX</c> and <c>LOCATE</c> take them the other way round.
	/// </summary>
	public virtual void WriteIndexOf(SqlWriter writer, SqlFragment operand, SqlFragment search)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("(CHARINDEX(").Write(search).Write(", ").Write(operand).Write(") - 1)");
	}

	/// <summary>
	/// Writes <see cref="string.Trim()"/>, <see cref="string.TrimStart()"/> or <see cref="string.TrimEnd()"/>. Without
	/// <paramref name="characters"/> white space is removed; otherwise every character of the parameter
	/// <paramref name="characters"/> (<paramref name="count"/> of them). Default: <c>LTRIM(RTRIM(x))</c>, and SQL Server
	/// 2022's <c>TRIM(chars FROM x)</c>, <c>LTRIM(x, chars)</c>, <c>RTRIM(x, chars)</c>.
	/// </summary>
	public virtual void WriteTrim(SqlWriter writer, SqlTrimKind kind, SqlFragment operand, SqlFragment? characters, int count)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (characters is not SqlFragment set)
		{
			_ = kind switch
			{
				SqlTrimKind.Start => writer.Write("LTRIM(").Write(operand).Write(')'),
				SqlTrimKind.End => writer.Write("RTRIM(").Write(operand).Write(')'),
				_ => writer.Write("LTRIM(RTRIM(").Write(operand).Write("))"),
			};
			return;
		}

		_ = kind switch
		{
			SqlTrimKind.Start => writer.Write("LTRIM(").Write(operand).Write(", ").Write(set).Write(')'),
			SqlTrimKind.End => writer.Write("RTRIM(").Write(operand).Write(", ").Write(set).Write(')'),
			_ => writer.Write("TRIM(").Write(set).Write(" FROM ").Write(operand).Write(')'),
		};
	}

	/// <summary>
	/// Writes <see cref="string.Contains(string)"/>, <see cref="string.StartsWith(string)"/> or
	/// <see cref="string.EndsWith(string)"/>, with the <see cref="StringComparison"/> the call passed, if any.
	/// <paramref name="pattern"/> is a parameter holding the text escaped with <see cref="EscapeLikePattern"/> and wrapped in
	/// <c>%</c> as <paramref name="kind"/> requires; <paramref name="value"/> is a parameter holding the raw text, for a
	/// dialect that does not use <c>LIKE</c>. Write one of the two: a parameter is declared only when written.
	/// </summary>
	public virtual void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (IsCaseInsensitive(comparison))
		{
			writer.Write("(LOWER(").Write(operand).Write(") LIKE LOWER(").Write(pattern).Write("))");
		}
		else
		{
			writer.Write('(').Write(operand).Write(" LIKE ").Write(pattern).Write(')');
		}
	}

	/// <summary>
	/// Escapes the <c>LIKE</c> wildcards of a text matched literally. Default: a backslash before <c>\</c>, <c>%</c> and
	/// <c>_</c>, the escape character of PostgreSQL's and MySQL's <c>LIKE</c>, and of a <c>LIKE</c> written with
	/// <c>ESCAPE '\'</c>.
	/// </summary>
	/// <param name="value">The raw text.</param>
	/// <returns>The escaped text.</returns>
	public virtual string EscapeLikePattern(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("%", "\\%", StringComparison.Ordinal)
			.Replace("_", "\\_", StringComparison.Ordinal);
	}

	/// <summary>
	/// Writes a date component. <see cref="SqlDatePart.DayOfWeek"/> must match <see cref="DayOfWeek"/> (0 = Sunday); the
	/// default uses <c>@@DATEFIRST</c> so that it does not depend on the session's <c>SET DATEFIRST</c>.
	/// </summary>
	public virtual void WriteDatePart(SqlWriter writer, SqlDatePart part, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		_ = part switch
		{
			SqlDatePart.DayOfWeek => writer.Write("((DATEPART(weekday, ").Write(operand).Write(") + @@DATEFIRST - 1) % 7)"),
			SqlDatePart.DayOfYear => writer.Write("DATEPART(dayofyear, ").Write(operand).Write(')'),
			SqlDatePart.Quarter => writer.Write("DATEPART(quarter, ").Write(operand).Write(')'),
			_ => writer.Write("DATEPART(").Write(part.ToString().ToUpperInvariant()).Write(", ").Write(operand).Write(')'),
		};
	}

	/// <summary>Writes the truncation of a date to midnight (<see cref="DateTime.Date"/>). Default: <c>CAST(x AS date)</c>.</summary>
	public virtual void WriteDateTruncate(SqlWriter writer, SqlFragment operand)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("CAST(").Write(operand).Write(" AS date)");
	}

	/// <summary>Writes the addition of <paramref name="amount"/> units to a date. Default: <c>DATEADD</c>.</summary>
	public virtual void WriteDateAdd(SqlWriter writer, SqlDateInterval interval, SqlFragment operand, SqlFragment amount)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write("DATEADD(").Write(interval.ToString().ToUpperInvariant()).Write(", ").Write(amount).Write(", ").Write(operand).Write(')');
	}

	/// <summary>
	/// Writes a <see cref="Math"/> method with its C# meaning: <c>Abs</c>, <c>Ceiling</c>, <c>Floor</c>, <c>Round</c>
	/// (always with its precision argument), <c>Sqrt</c>, <c>Pow</c>, <c>Exp</c>, <c>Log</c> (natural), <c>Log10</c>, <c>Sign</c>.
	/// </summary>
	public virtual void WriteMathFunction(SqlWriter writer, string methodName, IReadOnlyList<SqlFragment> arguments)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(arguments);
		string function = methodName switch
		{
			"Abs" => "ABS",
			"Ceiling" => "CEILING",
			"Floor" => "FLOOR",
			"Round" => "ROUND",
			"Sqrt" => "SQRT",
			"Pow" => "POWER",
			"Exp" => "EXP",
			"Log" => "LOG",
			"Log10" => "LOG10",
			"Sign" => "SIGN",
			_ => throw new NotSupportedException($"Math.{methodName} is not supported."),
		};

		writer.Write(function).Write('(');
		for (int i = 0; i < arguments.Count; i++)
		{
			if (i > 0)
			{
				writer.Write(", ");
			}

			writer.Write(arguments[i]);
		}

		writer.Write(')');
	}

	/// <summary>Writes the remainder operator. Default: <c>(a % b)</c>.</summary>
	public virtual void WriteModulo(SqlWriter writer, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.Write('(').Write(left).Write(" % ").Write(right).Write(')');
	}

	/// <summary>Writes a bitwise operator on integers (as <c>[Flags]</c> enums use). Default: <c>&amp;</c>, <c>|</c>, <c>^</c>.</summary>
	public virtual void WriteBitwise(SqlWriter writer, SqlBitwiseKind kind, SqlFragment left, SqlFragment right)
	{
		ArgumentNullException.ThrowIfNull(writer);
		string op = kind switch
		{
			SqlBitwiseKind.And => " & ",
			SqlBitwiseKind.Or => " | ",
			_ => " ^ ",
		};
		writer.Write('(').Write(left).Write(op).Write(right).Write(')');
	}

	/// <summary>
	/// Writes a set-membership test of <paramref name="column"/>. Default: <c>IN</c> lists
	/// (<see cref="SqlWriter.WriteInLists"/>) of at most <see cref="InClauseBatchSize"/> values; a table-valued or array
	/// parameter that the query required throws.
	/// </summary>
	public virtual void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet values, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(options);
		if (values.RequireProviderBinding)
		{
			throw new NotSupportedException(
				$"Table-valued and array parameters are not supported for dialect '{Dialect}'. Use a plain " +
				$"Contains or SqlFunctions.In, which is batched into IN lists of {MaxInClauseValues} values, " +
				"or stage the values in a temporary table.");
		}

		writer.WriteInLists(column, values, InClauseBatchSize(options));
	}

	/// <summary>Escapes a single-quoted string literal. Default: doubles the quote.</summary>
	/// <param name="value">The text.</param>
	/// <returns>The escaped text.</returns>
	public virtual string EscapeStringLiteral(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value.Replace("'", "''", StringComparison.Ordinal);
	}

	/// <summary>
	/// Returns the database's code of <paramref name="exception"/> as text — an error number, a SQLSTATE, <c>ORA-00060</c> —
	/// or <see langword="null"/> when the provider reports none. It is the span's <c>db.response.status_code</c> and the input
	/// of <see cref="IsTransient"/>. Default: <see cref="Common.DbException.SqlState"/>.
	/// </summary>
	/// <param name="exception">The provider's exception.</param>
	/// <returns>The code, or <see langword="null"/>.</returns>
	public virtual string? GetErrorCode(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return exception.SqlState;
	}

	/// <summary>
	/// Returns whether <paramref name="exception"/> is a failure that running the work again can cure — a deadlock, a
	/// serialization failure, a lost connection — rather than a fault of the statement. A read failing so outside a
	/// transaction runs again (<see cref="DataRetryOptions"/>), and <see cref="IDataUnitOfWork.ExecuteInTransactionAsync"/>
	/// runs its transaction again. A write runs again only on <see cref="IsTransientWithoutEffect"/>. Default:
	/// <see langword="false"/>.
	/// </summary>
	/// <param name="exception">The provider's exception.</param>
	/// <returns>Whether the failure is transient.</returns>
	public virtual bool IsTransient(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return false;
	}

	/// <summary>
	/// Returns whether <paramref name="exception"/> is a transient failure (<see cref="IsTransient"/>) that guarantees the
	/// statement had no effect — the server chose it as a deadlock victim, refused it as a serialization failure, or was too
	/// busy to start it. A write failing so outside a transaction runs again; after any other transient failure — a lost
	/// connection above all, after which the statement may have run — the write surfaces the provider's exception. Default:
	/// <see langword="false"/>.
	/// </summary>
	/// <param name="exception">The provider's exception.</param>
	/// <returns>Whether the failure is transient and the statement had no effect.</returns>
	public virtual bool IsTransientWithoutEffect(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return false;
	}

	/// <summary>Gets the size of one <c>IN</c> list: <see cref="MaxInClauseValues"/>, lowered by <see cref="DataSqlBuilderOptions.InClauseBatchSize"/>.</summary>
	protected int InClauseBatchSize(DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);
		return Math.Min(MaxInClauseValues, options.InClauseBatchSize ?? int.MaxValue);
	}

	/// <summary>Returns whether a <see cref="StringComparison"/> ignores case.</summary>
	protected static bool IsCaseInsensitive(StringComparison? comparison) =>
		comparison is StringComparison.OrdinalIgnoreCase
			or StringComparison.CurrentCultureIgnoreCase
			or StringComparison.InvariantCultureIgnoreCase;
}
