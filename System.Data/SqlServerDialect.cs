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
using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace System.Data;

/// <summary>
/// The SQL Server dialect: bracketed identifiers, <c>TOP</c> and <c>OFFSET … FETCH</c> paging, table-valued parameters for
/// large sets. Derive from it to adjust SQL Server's SQL; the shared instance is <see cref="SqlDialectDefinition.SqlServer"/>.
/// </summary>
public class SqlServerDialect : SqlDialectDefinition
{
	/// <inheritdoc/>
	public override SqlDialect Dialect => SqlDialect.SqlServer;

	/// <inheritdoc/>
	public override string ParameterPrefix => "@";

	/// <inheritdoc/>
	public override string LimitKeyword => "TOP";

	/// <inheritdoc/>
	public override bool LimitBeforeColumns => true;

	/// <inheritdoc/>
	/// <remarks>
	/// SQL Server's hard ceiling is the 2100-parameter limit per command, so this stays well below it and leaves room for
	/// other parameters in the same predicate.
	/// </remarks>
	public override int MaxInClauseValues => 2000;

	/// <inheritdoc/>
	public override int MaxSavepointNameLength => 32;

	/// <inheritdoc/>
	public override string QuoteIdentifier(string identifier) => Quote(identifier, '[', ']');

	/// <inheritdoc/>
	public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
	{
		ArgumentNullException.ThrowIfNull(writer);

		// A limit without an offset is TOP, written before the columns, unless a derived dialect turned TOP off: it is then
		// OFFSET 0 … FETCH. OFFSET/FETCH requires an ORDER BY clause.
		if (skip is null && take is null)
		{
			return;
		}

		if (!hasOrderBy)
		{
			writer.Write(" ORDER BY (SELECT NULL)");
		}

		writer.Write(" OFFSET ");
		_ = skip is SqlFragment offset ? writer.Write(offset) : writer.Write('0');
		writer.Write(" ROWS");
		if (take is SqlFragment fetch)
		{
			writer.Write(" FETCH NEXT ").Write(fetch).Write(" ROWS ONLY");
		}
	}

	/// <inheritdoc/>
	public override bool RowLockNeedsTable => true;

	/// <inheritdoc/>
	/// <remarks>SQL Server locks with table hints: an update lock, skipping the locked rows, at row granularity.</remarks>
	public override void WriteRowLock(SqlWriter writer, SqlRowLockPosition position)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (position == SqlRowLockPosition.AfterTable)
		{
			writer.Write(" WITH (UPDLOCK, READPAST, ROWLOCK)");
		}
	}

	/// <inheritdoc/>
	/// <remarks>An ordinal comparison uses a binary collation: the column's own collation may ignore case or accents.</remarks>
	public override void WriteLike(SqlWriter writer, SqlLikeKind kind, StringComparison? comparison, SqlFragment operand, SqlFragment pattern, SqlFragment value)
	{
		ArgumentNullException.ThrowIfNull(writer);
		if (comparison == StringComparison.Ordinal)
		{
			writer.Write('(').Write(operand).Write(" COLLATE Latin1_General_100_BIN2 LIKE ").Write(pattern).Write(')');
			return;
		}

		base.WriteLike(writer, kind, comparison, operand, pattern, value);
	}

	/// <inheritdoc/>
	/// <remarks>SQL Server escapes a wildcard by enclosing it in brackets.</remarks>
	public override string EscapeLikePattern(string value)
	{
		ArgumentNullException.ThrowIfNull(value);
		return value
			.Replace("[", "[[]", StringComparison.Ordinal)
			.Replace("%", "[%]", StringComparison.Ordinal)
			.Replace("_", "[_]", StringComparison.Ordinal);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// A set bound through <see cref="SqlFunctions.InTable{T}"/>, or reaching
	/// <see cref="DataSqlBuilderOptions.CollectionParameterThreshold"/> with a table type registered in
	/// <see cref="DataSqlBuilderOptions.TableTypeNames"/>, becomes one table-valued parameter; any other set is written as
	/// <c>IN</c> lists.
	/// </remarks>
	public override void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet values, DataSqlBuilderOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(values);
		ArgumentNullException.ThrowIfNull(options);

		string? resolved = values.TableTypeName;
		if (resolved is null && options.UseCollectionParameters && values.Values.Count >= options.CollectionParameterThreshold)
		{
			_ = options.TableTypeNames.TryGetValue(NormalizeElementType(values.ElementType), out resolved);
		}

		if (resolved is null)
		{
			if (values.RequireProviderBinding)
			{
				throw new NotSupportedException(
					"A table-valued parameter requires a user-defined table type name. Pass one to " +
					$"SqlFunctions.InTable, or register one for '{NormalizeElementType(values.ElementType)}' in " +
					"DataSqlBuilderOptions.TableTypeNames. SqlFunctions.InArray has no SQL Server equivalent.");
			}

			// One parameter per value would take the command to SQL Server's limit: the values travel as one JSON array.
			if (writer.Parameters.Count + values.Values.Count >= MaxParametersPerCommand)
			{
				WriteJsonList(writer, column, values);
				return;
			}

			writer.WriteInLists(column, values, InClauseBatchSize(options));
			return;
		}

		Action<Common.DbParameter, string> configure = options.ConfigureTableValuedParameter
			?? throw new NotSupportedException(
				$"The set bound to the table type '{resolved}' needs DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter)}: " +
				"Xpandables.Data does not reference the provider, so the application sets the parameter's TypeName and " +
				"SqlDbType.Structured there." +
				(values.TableTypeName is null
					? $" Set DataSqlBuilderOptions.{nameof(DataSqlBuilderOptions.UseCollectionParameters)} to false for chunked IN lists instead."
					: " SqlFunctions.InTable always binds a table-valued parameter."));

		// SELECT * rather than a named column: the inner column name belongs to the user-defined table type, and
		// table-valued parameter columns bind by ordinal anyway.
		writer.Write('(').Write(column).Write(" IN (SELECT * FROM ")
			.WriteParameter(name => new SqlParameter
			{
				Name = name,
				Kind = SqlParameterKind.TableValued,
				TypeName = resolved,
				ConfigureTableValued = configure,
				ElementType = values.ElementType,
				Values = values.Values,
			})
			.Write("))");
	}

	/// <summary>Writes <c>(column IN (SELECT value FROM OPENJSON(@p) WITH (value type '$')))</c> over one JSON array parameter.</summary>
	private static void WriteJsonList(SqlWriter writer, SqlFragment column, SqlValueSet values)
	{
		string json = JsonArray(values, out string sqlType);
		_ = writer.Write('(').Write(column).Write(" IN (SELECT value FROM OPENJSON(")
			.WriteParameter(name => new SqlParameter { Name = name, Value = json, Type = typeof(string), DbType = DbType.String })
			.Write(") WITH (value ").Write(sqlType).Write(" '$')))");
	}

	/// <summary>The values as a JSON array, each converted as the column binds it, and the SQL type OPENJSON reads them as.</summary>
	private static string JsonArray(SqlValueSet values, out string sqlType)
	{
		// The type comes from the column, never from a value: the first one may be anything the column holds.
		SqlParameter sample = values.CreateParameter("v", values.Values[0]);
		Type type = NormalizeElementType(values.ElementType);
		if (type != typeof(string) && sample.Value is string)
		{
			type = typeof(string);
		}

		sqlType = JsonColumnType(type, sample.DbType is DbType.AnsiString);
		var buffer = new ArrayBufferWriter<byte>();
		using (var json = new Utf8JsonWriter(buffer))
		{
			json.WriteStartArray();
			for (int i = 0; i < values.Values.Count; i++)
			{
				// The column's own binding: a data value unwrapped, an enum on a text column named.
				object? value = (i == 0 ? sample : values.CreateParameter("v", values.Values[i])).Value;
				if (value is Enum member)
				{
					value = Convert.ChangeType(member, Enum.GetUnderlyingType(member.GetType()), CultureInfo.InvariantCulture);
				}

				WriteJsonValue(json, value);
			}

			json.WriteEndArray();
		}

		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	private static string JsonColumnType(Type type, bool ansi)
	{
		if (type == typeof(string))
		{
			return ansi ? "varchar(max)" : "nvarchar(max)";
		}

		if (type == typeof(int)) { return "int"; }
		if (type == typeof(long)) { return "bigint"; }
		if (type == typeof(short)) { return "smallint"; }
		if (type == typeof(byte)) { return "tinyint"; }
		if (type == typeof(bool)) { return "bit"; }
		if (type == typeof(decimal)) { return "decimal(38, 10)"; }
		if (type == typeof(double)) { return "float"; }
		if (type == typeof(float)) { return "real"; }
		if (type == typeof(Guid)) { return "uniqueidentifier"; }
		if (type == typeof(DateTime)) { return "datetime2"; }
		if (type == typeof(DateTimeOffset)) { return "datetimeoffset"; }
		if (type == typeof(DateOnly)) { return "date"; }
		if (type == typeof(TimeOnly) || type == typeof(TimeSpan)) { return "time"; }
		if (type == typeof(char)) { return "nchar(1)"; }
		throw UnsupportedJsonType(type);
	}

	private static void WriteJsonValue(Utf8JsonWriter json, object? value)
	{
		switch (value)
		{
			case null: json.WriteNullValue(); break;
			case string text: json.WriteStringValue(text); break;
			case bool flag: json.WriteBooleanValue(flag); break;
			case int number: json.WriteNumberValue(number); break;
			case long number: json.WriteNumberValue(number); break;
			case short number: json.WriteNumberValue(number); break;
			case byte number: json.WriteNumberValue(number); break;
			case decimal number when decimal.Round(number, 10) == number: json.WriteNumberValue(number); break;
			case decimal number: throw new NotSupportedException($"The decimal {number.ToString(CultureInfo.InvariantCulture)} has a nonzero digit past the tenth decimal, which a decimal(38, 10) JSON column would round: pass fewer values, or bind a table type (SqlFunctions.InTable).");
			case double number when double.IsFinite(number): json.WriteNumberValue(number); break;
			case double number: throw new NotSupportedException($"The double {number.ToString(CultureInfo.InvariantCulture)} has no JSON form: pass fewer values, or bind a table type (SqlFunctions.InTable).");
			case float number when float.IsFinite(number): json.WriteNumberValue(number); break;
			case float number: throw new NotSupportedException($"The float {number.ToString(CultureInfo.InvariantCulture)} has no JSON form: pass fewer values, or bind a table type (SqlFunctions.InTable).");
			case Guid guid: json.WriteStringValue(guid); break;
			case DateTime time: json.WriteStringValue(time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture)); break;
			case DateTimeOffset time: json.WriteStringValue(time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture)); break;
			case DateOnly date: json.WriteStringValue(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); break;
			case TimeOnly time: json.WriteStringValue(time.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture)); break;
			case TimeSpan time when time >= TimeSpan.Zero && time < TimeSpan.FromDays(1): json.WriteStringValue(time.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)); break;
			case TimeSpan time: throw new NotSupportedException($"The TimeSpan {time.ToString("c", CultureInfo.InvariantCulture)} is outside 00:00 to 24:00, which a time JSON column cannot hold: pass fewer values, or bind a table type (SqlFunctions.InTable).");
			case char character: json.WriteStringValue(character.ToString()); break;
			default: throw UnsupportedJsonType(value.GetType());
		}
	}

	private static NotSupportedException UnsupportedJsonType(Type type) => new(
		$"A list of {type.Name} values reaches SQL Server's parameter limit and has no JSON form: pass fewer values, " +
		"or bind a table type (SqlFunctions.InTable).");

	private static Type NormalizeElementType(Type elementType)
	{
		Type type = Nullable.GetUnderlyingType(elementType) ?? elementType;
		return type.IsEnum ? Enum.GetUnderlyingType(type) : type;
	}

	private static readonly FrozenSet<string> _transientErrors = FrozenSet.ToFrozenSet(
		["233", "64", "1205", "3960", "4060", "10053", "10054", "10060", "10928", "10929", "40197", "40501", "40613", "49918", "49919", "49920"],
		StringComparer.Ordinal);

	/// <inheritdoc/>
	/// <remarks>SqlClient writes the number of the first error in the exception's <c>HelpLink.EvtID</c> data entry.</remarks>
	public override string? GetErrorCode(Common.DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		return exception.Data["HelpLink.EvtID"] as string;
	}

	/// <inheritdoc/>
	/// <remarks>A deadlock victim (1205), a snapshot update conflict (3960), a database not yet available (4060), the Azure
	/// SQL service errors (10928, 10929, 40197, 40501, 40613, 49918-49920) and the transport errors of a lost connection
	/// (233, 64, 10053, 10054, 10060), which only a read runs again. A timeout (-2) is not transient: the command may still
	/// be running on the server.</remarks>
	public override bool IsTransient(Common.DbException exception) =>
		GetErrorCode(exception) is { } code && _transientErrors.Contains(code);

	/// <inheritdoc/>
	/// <remarks>A deadlock victim (1205) and a snapshot update conflict (3960) are rolled back; a service busy (40501) or a
	/// database unavailable (40613) refuses the request before it runs.</remarks>
	public override bool IsTransientWithoutEffect(Common.DbException exception) =>
		GetErrorCode(exception) is "1205" or "3960" or "40501" or "40613";
}
