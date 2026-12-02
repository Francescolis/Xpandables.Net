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
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;

using Bindings = System.Collections.Generic.IReadOnlyDictionary<System.Linq.Expressions.ParameterExpression, System.Data.TableBinding>;

namespace System.Data;

/// <summary>
/// Translates queries and writes to SQL for the dialect a <see cref="SqlDialectDefinition"/> describes. The builder holds
/// every translation rule; the definition says how its database spells the constructs dialects write differently.
/// </summary>
/// <remarks>
/// <para>
/// Every statement is written once, from start to end, into one <see cref="SqlWriter"/>: building it costs time linear in
/// its size. Parameters are named in the order their placeholders appear in the SQL text.
/// </para>
/// <para>
/// The class is not sealed, so that the named builders (<see cref="MsDataSqlBuilder"/>, <see cref="PostgreDataSqlBuilder"/>,
/// <see cref="MyDataSqlBuilder"/>, <see cref="OracleDataSqlBuilder"/>, <see cref="LiteDataSqlBuilder"/>) can derive from it,
/// but it has no virtual or protected member: deriving from it cannot change what it writes. Adjust a dialect by deriving
/// a <see cref="SqlDialectDefinition"/> instead.
/// </para>
/// <para>Supported expressions: comparisons, logical and bitwise operators, arithmetic, nullable access, string, date and
/// <see cref="Math"/> methods, collection membership, conditionals, and the <see cref="SqlFunctions"/> markers.</para>
/// </remarks>
public partial class DataSqlBuilder : IDataSqlBuilder
{
	/// <summary>
	/// The column that <see cref="BuildSelectWithTotal"/> adds last to the SELECT: the number of rows the query matches
	/// before paging.
	/// </summary>
	internal const string TotalCountColumn = "xpandables_total_count";

	private const string AlwaysTrue = "(1 = 1)";
	private const string AlwaysFalse = "(1 = 0)";

	private readonly ConcurrentDictionary<Type, InsertColumn[]> _insertColumnsCache = new();
	private readonly ConcurrentDictionary<Type, string> _insertColumnListCache = new();
	private readonly ConcurrentDictionary<Type, string> _tableNameCache = new();

	// Quoted names are written into every statement: each is quoted once per builder. The caches are bounded, since a
	// quoted name may come from the caller (an alias, a raw source).
	private const int QuotedNamesLimit = 4096;
	private readonly ConcurrentDictionary<string, string> _quotedNames = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<(string Alias, string Column), string> _qualifiedColumns = new();
	private int _quotedNamesCount;
	private int _qualifiedColumnsCount;

	/// <summary>
	/// Initializes a builder for the dialect <paramref name="definition"/> describes.
	/// </summary>
	/// <param name="definition">The dialect: a built-in such as <see cref="SqlDialectDefinition.SqlServer"/>, or a custom one.</param>
	/// <param name="options">The options governing translation. When <see langword="null"/>, defaults are used.</param>
	/// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="options"/> are invalid.</exception>
	public DataSqlBuilder(SqlDialectDefinition definition, DataSqlBuilderOptions? options = null)
	{
		ArgumentNullException.ThrowIfNull(definition);
		Definition = definition;
		Options = options ?? DataSqlBuilderOptions.Default;
		if (DataSqlBuilderOptions.Validate(Options) is { } error)
		{
			throw new ArgumentOutOfRangeException(nameof(options), error);
		}
	}

	/// <summary>Gets the dialect this builder writes.</summary>
	public SqlDialectDefinition Definition { get; }

	/// <summary>Gets the options governing how expressions are translated to SQL.</summary>
	public DataSqlBuilderOptions Options { get; }

	/// <inheritdoc />
	public SqlDialect Dialect => Definition.Dialect;

	/// <summary>Gets the parameter prefix of the dialect: <c>@</c> or <c>:</c>.</summary>
	public string ParameterPrefix => Definition.ParameterPrefix;

	/// <summary>
	/// Gets the most parameters one command may carry on this database. A batch insert run by the repository is split into
	/// commands that stay below it.
	/// </summary>
	public int MaxParametersPerCommand => Definition.MaxParametersPerCommand;

	/// <summary>Gets the most rows one multi-row <c>INSERT … VALUES</c> may carry.</summary>
	public int MaxRowsPerInsert => Definition.MaxRowsPerInsert;

	/// <summary>Quotes an identifier as the dialect does.</summary>
	/// <param name="identifier">The unquoted identifier.</param>
	/// <returns>The quoted identifier.</returns>
	public string QuoteIdentifier(string identifier)
	{
		ArgumentNullException.ThrowIfNull(identifier);
		if (_quotedNames.TryGetValue(identifier, out string? quoted))
		{
			return quoted;
		}

		quoted = Definition.QuoteIdentifier(identifier);
		if (Volatile.Read(ref _quotedNamesCount) < QuotedNamesLimit && _quotedNames.TryAdd(identifier, quoted))
		{
			_ = Interlocked.Increment(ref _quotedNamesCount);
		}

		return quoted;
	}

	/// <summary>The column <paramref name="column"/> of the table aliased <paramref name="alias"/>, quoted.</summary>
	private string QualifyColumn(string alias, string column)
	{
		if (_qualifiedColumns.TryGetValue((alias, column), out string? qualified))
		{
			return qualified;
		}

		qualified = $"{alias}.{QuoteIdentifier(column)}";
		if (Volatile.Read(ref _qualifiedColumnsCount) < QuotedNamesLimit && _qualifiedColumns.TryAdd((alias, column), qualified))
		{
			_ = Interlocked.Increment(ref _qualifiedColumnsCount);
		}

		return qualified;
	}

	/// <inheritdoc />
	public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		WriteSelect(w, query, limit: null, forExists: false, out IReadOnlyList<int>? layout);
		return w.ToResult() with { ProjectionLayout = layout };
	}

	/// <inheritdoc />
	public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query, int? limit)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		if (limit is < 0)
		{
			throw new ArgumentOutOfRangeException(nameof(limit), limit, "The row limit must be non-negative.");
		}

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		WriteSelect(w, query, limit, forExists: false, out IReadOnlyList<int>? layout);
		return w.ToResult() with { ProjectionLayout = layout };
	}

	/// <inheritdoc />
	public SqlQueryResult BuildExists<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		w.Write("SELECT CASE WHEN EXISTS (");
		WriteSelect(w, query, limit: null, forExists: true, out _);
		w.Write(") THEN 1 ELSE 0 END").Write(Definition.ExistsFromClause);
		return w.ToResult();
	}

	/// <summary>
	/// Builds the SELECT of a paged query with the total of matching rows as its last column (<c>COUNT(*) OVER()</c>,
	/// evaluated before OFFSET/LIMIT), so the page carries its own total.
	/// </summary>
	internal SqlQueryResult BuildSelectWithTotal<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		WriteSelect(w, query, limit: null, forExists: false, out IReadOnlyList<int>? layout, withTotal: true);
		return w.ToResult() with { ProjectionLayout = layout };
	}

	/// <summary>
	/// Writes a SELECT statement into a writer the caller owns. This is how a query becomes the derived table of another
	/// (<see cref="DataQuerySource.Subquery{TData, TResult}(IDataQuery{TData, TResult})"/>): sharing the writer keeps
	/// parameter names unique across the outer and inner statements.
	/// </summary>
	internal void WriteSelectInto<TEntity, TResult>(IDataQuery<TEntity, TResult> query, SqlWriter writer)
		where TEntity : class
	{
		if (query.IsForUpdateSkipLocked)
		{
			throw new NotSupportedException(
				"A query that uses ForUpdateSkipLocked cannot be a subquery or a derived table: lock the outer query instead.");
		}

		WriteSelect(writer, query, limit: null, forExists: false, out _);
	}

	/// <summary>
	/// Declares a parameter for a value interpolated into a <see cref="DataQuerySource"/> and returns its placeholder, so the
	/// value never becomes SQL text.
	/// </summary>
	internal static string AddSourceParameter(object? value, SqlWriter writer) =>
		writer.AddParameter(CreateSqlParameter(writer.NextParameterName, value, null));

	/// <inheritdoc />
	public SqlQueryResult BuildCount<TEntity, TResult>(IDataQuery<TEntity, TResult> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		List<TableBinding> bindings = BuildTableBindings(query, GetColumnBindingsForType(typeof(TEntity)));
		// GROUP BY, DISTINCT and an aggregate without GROUP BY all change what a row is: count the statement's own rows.
		bool aggregates = AggregatesWithoutGroupBy(query);
		bool requiresSubquery = query.GroupBy.Count > 0 || query.IsDistinct || aggregates;
		if (requiresSubquery)
		{
			w.Write("SELECT COUNT(*) FROM (");
		}

		w.Write("SELECT ");
		if (query.IsDistinct)
		{
			// DISTINCT applies to the projected columns: counting "SELECT 1" rows would count duplicates.
			Bindings selectorParameters = BuildParameterBindings(query.Selector, bindings);
			w.Write("DISTINCT ");
			int start = w.Length;
			WriteSelectColumns(w, query.Selector, selectorParameters, query.SelectorEvaluation);
			w.Write(FormatColumnList(NameDerivedColumns(w.Cut(start))));
		}
		else if (aggregates)
		{
			// An aggregate keeps the derived table at its one row (none when HAVING rejects it), as the query reads.
			w.Write("COUNT(*) AS c0");
		}
		else
		{
			w.Write(requiresSubquery ? "1 AS c0" : "COUNT(*)");
		}

		w.Write("\nFROM ");
		WriteFromSource(w, query.Source, GetTableName<TEntity>(), bindings[0].Alias);
		WriteJoins(w, query.Joins, bindings);
		WriteWhere(w, query.Predicate, bindings);
		WriteGroupBy(w, query.GroupBy, bindings);
		WriteHaving(w, query.Having, bindings);

		// Without AS: Oracle rejects it before a table alias, and every dialect accepts its absence.
		if (requiresSubquery)
		{
			w.Write(") CountQuery");
		}

		return w.ToResult();
	}

	/// <inheritdoc />
	public SqlQueryResult BuildInsert<TEntity>(TEntity entity)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entity);
		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		DataRecordMetadata<TEntity> metadata = DataRecords.Get<TEntity>();
		int[] generated = GeneratedColumns(metadata, onUpdate: false);
		DataColumnMetadata? identity = IdentityColumn(metadata);

		// A dialect that selects the inserted row again cannot find a row with neither identity nor key: insert only.
		if (generated.Length == 0 || (identity is null && metadata.Keys.Count == 0 && Definition.SelectsInsertedRowByKey))
		{
			WriteInsert(w, [entity], 0, 1, GetInsertColumns(typeof(TEntity)));
			return w.ToResult();
		}

		// Every generated column is read back in the same round trip.
		InsertColumn[] columns = GetInsertColumns(typeof(TEntity));
		string values = RenderInsertValues(w, entity, columns, new StringBuilder(columns.Length * 8));
		IReadOnlyDictionary<string, ColumnBinding> bindings = GetColumnBindingsForType(typeof(TEntity));
		Definition.WriteInsertReturning(w, new SqlInsertReturning(
			GetTableName<TEntity>(),
			RenderInsertColumns(typeof(TEntity), columns),
			values,
			ReturnedColumns(metadata, generated),
			identity is null ? null : QuoteIdentifier(identity.ColumnName),
			w.Defer(x => WriteMatchByKey(x, metadata, entity, bindings, withTokens: false))));
		return w.ToResult() with { GeneratedColumns = generated };
	}

	/// <inheritdoc/>
	/// <remarks>The statement is <see cref="BuildInsert{TEntity}(TEntity)"/>'s: the identity is one of the generated columns it returns.</remarks>
	public SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(data);
		_ = IdentityColumn(DataRecords.Get<TData>())
			?? throw new InvalidOperationException(
				$"'{typeof(TData).Name}' has no property marked [DatabaseGenerated(DatabaseGeneratedOption.Identity)].");
		return BuildInsert(data);
	}

	private static DataColumnMetadata? IdentityColumn(DataRecordMetadata metadata)
	{
		foreach (DataColumnMetadata column in metadata.Columns)
		{
			if (column.Generation == DataColumnGeneration.Identity)
			{
				return column;
			}
		}

		return null;
	}

	/// <inheritdoc />
	public SqlQueryResult BuildInsertBatch<TEntity>(IEnumerable<TEntity> entities)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entities);

		TEntity[] entityList = [.. entities];
		if (entityList.Length == 0)
		{
			return SqlQueryResult.Empty;
		}

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		WriteInsert(w, entityList, 0, entityList.Length, GetInsertColumns(typeof(TEntity)));
		return w.ToResult();
	}

	/// <summary>
	/// Splits a batch insert into statements that stay within <see cref="MaxParametersPerCommand"/> and
	/// <see cref="MaxRowsPerInsert"/>.
	/// </summary>
	internal IEnumerable<SqlQueryResult> BuildInsertBatches<TEntity>(IReadOnlyList<TEntity> entities)
		where TEntity : class
	{
		InsertColumn[] columns = GetInsertColumns(typeof(TEntity));

		// Strictly below the parameter limit: SQL Server counts the statement text as one more parameter.
		int rowsPerStatement = Math.Min(MaxRowsPerInsert, Math.Max(1, (MaxParametersPerCommand - 1) / Math.Max(1, columns.Length)));
		for (int start = 0; start < entities.Count; start += rowsPerStatement)
		{
			SqlWriter w = NewWriter();
			WriteInsert(w, entities, start, Math.Min(rowsPerStatement, entities.Count - start), columns);
			yield return w.ToResult();
		}
	}

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">A conflict-key column is generated by the database, or the record has
	/// no key and no conflict key is given.</exception>
	/// <exception cref="NotSupportedException"><paramref name="conflictKey"/> selects something other than properties.</exception>
	public SqlQueryResult BuildUpsert<TEntity>(IReadOnlyList<TEntity> entities, LambdaExpression? conflictKey = null)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entities);
		if (entities.Count == 0)
		{
			return SqlQueryResult.Empty;
		}

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		WriteUpsert(w, entities, 0, entities.Count, GetInsertColumns(typeof(TEntity)), UpsertKey(typeof(TEntity), conflictKey));
		return w.ToResult();
	}

	/// <summary>
	/// Splits an upsert into statements within <see cref="MaxParametersPerCommand"/> and <see cref="MaxRowsPerInsert"/>,
	/// all built before the first runs.
	/// </summary>
	internal IEnumerable<SqlQueryResult> BuildUpsertBatches<TEntity>(IReadOnlyList<TEntity> entities, LambdaExpression? conflictKey)
		where TEntity : class
	{
		InsertColumn[] columns = GetInsertColumns(typeof(TEntity));
		string[] key = UpsertKey(typeof(TEntity), conflictKey);

		// Strictly below the parameter limit: SQL Server counts the statement text as one more parameter.
		int rowsPerStatement = Math.Min(MaxRowsPerInsert, Math.Max(1, (MaxParametersPerCommand - 1) / Math.Max(1, columns.Length)));
		var statements = new List<SqlQueryResult>();
		for (int start = 0; start < entities.Count; start += rowsPerStatement)
		{
			SqlWriter w = NewWriter();
			WriteUpsert(w, entities, start, Math.Min(rowsPerStatement, entities.Count - start), columns, key);
			statements.Add(w.ToResult());
		}

		return statements;
	}

	/// <inheritdoc />
	public SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(updater);

		if (query.Source is not null)
		{
			throw new InvalidOperationException("UPDATE operations are not supported when a custom source is specified. Use the default table name instead.");
		}

		if (updater.Updates.Count == 0)
		{
			throw new InvalidOperationException("The updater must contain at least one property update.");
		}

		ThrowIfNotAFilter(query, "UPDATE");

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		var bindings = new List<TableBinding> { new(typeof(TEntity), "", GetColumnBindingsForType(typeof(TEntity))) };

		w.Write("UPDATE ").Write(GetTableName<TEntity>()).Write(" SET ");
		for (int i = 0; i < updater.Updates.Count; i++)
		{
			if (i > 0)
			{
				w.Write(",\n    ");
			}

			WriteSetClause(w, updater.Updates[i], bindings);
		}

		WriteWhere(w, query.Predicate, bindings);
		return w.ToResult();
	}

	// An UPDATE or DELETE is written from the query's predicate only. Limits, ordering, grouping, DISTINCT and joins
	// would be dropped, and the statement would reach rows the query excludes (every row, for a Take): refuse them.
	// The repository calls it too, so a custom IDataSqlBuilder cannot write such a statement through it.
	internal static void ThrowIfNotAFilter<TEntity>(IDataQuery<TEntity, TEntity> query, string statement)
		where TEntity : class
	{
		string? clause =
			query.Joins.Count > 0 ? "a join"
			: query.Skip is not null ? "Skip"
			: query.Take is not null ? "Take"
			: query.Top is not null ? "Top"
			: query.OrderBy.Count > 0 ? "an ordering"
			: query.GroupBy.Count > 0 ? "a grouping"
			: query.Having is not null ? "Having"
			: query.IsDistinct ? "Distinct"
			: null;

		if (clause is not null)
		{
			throw new NotSupportedException(
				$"{statement} by query takes a filter only, but the query has {clause}. Select the keys of the rows to change with that query, then {statement} the rows whose key is in that list.");
		}
	}

	/// <inheritdoc />
	public SqlQueryResult BuildDelete<TEntity>(IDataQuery<TEntity, TEntity> query)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);

		if (query.Source is not null)
		{
			throw new InvalidOperationException("DELETE operations are not supported when a custom source is specified. Use the default table name instead.");
		}

		ThrowIfNotAFilter(query, "DELETE");

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		var bindings = new List<TableBinding> { new(typeof(TEntity), "", GetColumnBindingsForType(typeof(TEntity))) };

		w.Write("DELETE FROM ").Write(GetTableName<TEntity>());
		WriteWhere(w, query.Predicate, bindings);
		return w.ToResult();
	}

	/// <inheritdoc />
	public SqlQueryResult BuildUpdateByKey<TEntity>(TEntity entity)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entity);

		DataRecordMetadata<TEntity> metadata = DataRecords.Get<TEntity>();
		ThrowIfKeyless(metadata);
		IReadOnlyDictionary<string, ColumnBinding> bindings = GetColumnBindingsForType(typeof(TEntity));
		if (!metadata.Columns.Any(column => column.Generation == DataColumnGeneration.None && (!column.IsKey || column.IsConcurrencyToken)))
		{
			throw new InvalidOperationException($"'{typeof(TEntity).Name}' has no column to update.");
		}

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		int[] generated = GeneratedColumns(metadata, onUpdate: true);
		if (generated.Length > 0)
		{
			// The columns the database recomputes are read back in the same round trip.
			Definition.WriteUpdateReturning(w, new SqlUpdateReturning(
				GetTableName<TEntity>(),
				w.Defer(x => WriteUpdateSet(x, metadata, entity, bindings)),
				w.Defer(x => WriteMatchByKey(x, metadata, entity, bindings)),
				ReturnedColumns(metadata, generated),
				w.Defer(x => WriteMatchByKey(x, metadata, entity, bindings, withTokens: false))));
			return w.ToResult() with { GeneratedColumns = generated };
		}

		w.Write("UPDATE ").Write(GetTableName<TEntity>()).Write(" SET ");
		WriteUpdateSet(w, metadata, entity, bindings);
		w.Write(" WHERE ");
		WriteMatchByKey(w, metadata, entity, bindings);
		return w.ToResult();
	}

	// Every mapped column that is not a key, not generated and not a concurrency token; each [ConcurrencyCheck] version is
	// incremented.
	private void WriteUpdateSet<TEntity>(
		SqlWriter w,
		DataRecordMetadata<TEntity> metadata,
		TEntity entity,
		IReadOnlyDictionary<string, ColumnBinding> bindings)
	{
		bool any = false;
		for (int i = 0; i < metadata.Columns.Count; i++)
		{
			DataColumnMetadata column = metadata.Columns[i];
			string name = QuoteIdentifier(column.ColumnName);
			if (column.IsConcurrencyToken && column.Generation == DataColumnGeneration.None)
			{
				// A [ConcurrencyCheck] version: the statement increments it, the repository increments the entity.
				WriteSeparator(w, ref any, ", ");
				w.Write(name).Write(" = ").Write(name).Write(" + 1");
			}
			else if (!column.IsKey && !column.IsConcurrencyToken && column.Generation == DataColumnGeneration.None)
			{
				WriteSeparator(w, ref any, ", ");
				w.Write(name).Write(" = ");
				WriteValueParameter(w, metadata.GetValue(entity, i), bindings[column.PropertyName]);
			}
		}
	}

	/// <summary>
	/// The indexes of the columns the database generates, in metadata order: every generated column after an INSERT; the
	/// computed columns and the row version after an UPDATE (an identity never changes).
	/// </summary>
	private static int[] GeneratedColumns(DataRecordMetadata metadata, bool onUpdate)
	{
		var indexes = new List<int>();
		for (int i = 0; i < metadata.Columns.Count; i++)
		{
			DataColumnGeneration generation = metadata.Columns[i].Generation;
			if (generation != DataColumnGeneration.None && !(onUpdate && generation == DataColumnGeneration.Identity))
			{
				indexes.Add(i);
			}
		}

		return [.. indexes];
	}

	private IReadOnlyList<SqlReturnedColumn> ReturnedColumns(DataRecordMetadata metadata, int[] indexes) =>
		[.. indexes.Select(index => new SqlReturnedColumn(QuoteIdentifier(metadata.Columns[index].ColumnName), metadata.Columns[index].ClrType))];

	/// <inheritdoc />
	public SqlQueryResult BuildDeleteByKey<TEntity>(TEntity entity)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(entity);

		DataRecordMetadata<TEntity> metadata = DataRecords.Get<TEntity>();
		ThrowIfKeyless(metadata);

		using TranslationScope translation = default;
		SqlWriter w = NewWriter();
		w.Write("DELETE FROM ").Write(GetTableName<TEntity>()).Write(" WHERE ");
		WriteMatchByKey(w, metadata, entity, GetColumnBindingsForType(typeof(TEntity)));
		return w.ToResult();
	}

	private SqlWriter NewWriter() => new(Definition);

	private void WriteSelect<TEntity, TResult>(
		SqlWriter w,
		IDataQuery<TEntity, TResult> query,
		int? limit,
		bool forExists,
		out IReadOnlyList<int>? projectionLayout,
		bool withTotal = false)
		where TEntity : class
	{
		ArgumentNullException.ThrowIfNull(query);
		if ((query.Skip.HasValue || query.Take.HasValue) && query.OrderBy.Count == 0 && !forExists && !Options.AllowUnorderedPaging)
		{
			throw new InvalidOperationException(
				"Skip and Take page through rows in the order of OrderBy, and the query has none: pages would overlap and miss " +
				"rows. Add OrderBy (with a unique key last), use Top for any n rows, or set DataSqlBuilderOptions.AllowUnorderedPaging.");
		}

		(int? top, int? take) = MergeLimit(query.Top, query.Take, limit);
		List<TableBinding> bindings = BuildTableBindings(query, GetColumnBindingsForType(typeof(TEntity)));
		Bindings selectorParameters = BuildParameterBindings(query.Selector, bindings);
		projectionLayout = query.SelectorEvaluation == SelectorEvaluation.Client && query.Selector.Parameters.Count > 1
			? ClientProjectionLayout(selectorParameters)
			: null;

		w.Write("SELECT ");
		if (query.IsDistinct)
		{
			w.Write("DISTINCT ");
		}

		bool limitBeforeColumns = Definition.LimitBeforeColumns && (top.HasValue || take.HasValue && !query.Skip.HasValue);
		if (limitBeforeColumns)
		{
			// TOP 10 is valid; TOP @p0 is not: a parameter needs the parenthesized form.
			int value = top ?? take!.Value;
			w.Write(Definition.LimitKeyword).Write(' ');
			if (DataQueryArgs.TryGetPagingSlot(value, out _, out _))
			{
				w.Write('(').Write(PagingText(w, value)).Write(')');
			}
			else
			{
				w.Write(PagingText(w, value));
			}

			w.Write(' ');
		}

		int columnsStart = w.Length;
		WriteSelectColumns(w, query.Selector, selectorParameters, query.SelectorEvaluation);
		w.Write(FormatColumnList(w.Cut(columnsStart)));
		if (withTotal)
		{
			w.Write(", COUNT(*) OVER() AS ").Write(QuoteIdentifier(TotalCountColumn));
		}

		w.Write("\nFROM ");
		WriteFromSource(w, query.Source, GetTableName<TEntity>(), bindings[0].Alias);

		bool locks = query.IsForUpdateSkipLocked && !forExists;
		if (locks)
		{
			if (query.Source is not null && Definition.RowLockNeedsTable)
			{
				throw new NotSupportedException(
					$"ForUpdateSkipLocked on {Definition.Dialect} hints a table: a query over a source or subquery has none. Lock a query over a table.");
			}

			Definition.WriteRowLock(w, SqlRowLockPosition.AfterTable);
		}

		WriteJoins(w, query.Joins, bindings);
		WriteWhere(w, query.Predicate, bindings);
		WriteGroupBy(w, query.GroupBy, bindings);
		WriteHaving(w, query.Having, bindings);

		// ORDER BY is omitted inside EXISTS when nothing is paged: it cannot change the answer, and SQL Server rejects
		// ORDER BY in a subquery without TOP/OFFSET.
		bool paged = query.Skip.HasValue || take.HasValue || top.HasValue;
		bool hasOrderBy = query.OrderBy.Count > 0 && (!forExists || paged);
		if (hasOrderBy)
		{
			w.Write("\nORDER BY ");
			bool first = true;
			foreach (OrderClause order in query.OrderBy)
			{
				Bindings orderBindings = BuildParameterBindings(order.KeySelector, bindings);
				WriteExpandedColumns(w, order.KeySelector.Body, orderBindings, order.Descending ? " DESC" : " ASC", ref first);
			}
		}

		// Skip is reserved before the fetch so compiled-query placeholders keep their names. A limit already
		// written before the columns is not passed again: a second placeholder for the same slot would be unreferenced.
		SqlFragment? skip = query.Skip is int s ? w.Literal(PagingText(w, s)) : null;
		SqlFragment? fetch = !limitBeforeColumns && (take ?? top) is int f ? w.Literal(PagingText(w, f)) : null;
		Definition.WritePaging(w, skip, fetch, hasOrderBy);
		if (locks)
		{
			Definition.WriteRowLock(w, SqlRowLockPosition.End);
		}
	}

	/// <summary>
	/// Merges a row limit with a literal Take/Top (the smaller wins). A Take/Top read from a compiled-query argument is a
	/// placeholder whose value is unknown here, so it is kept and the limit is not applied.
	/// </summary>
	private static (int? Top, int? Take) MergeLimit(int? top, int? take, int? limit)
	{
		if (limit is int rows)
		{
			if (top is null && take is null)
			{
				take = rows;
			}
			else if (top is int t && !DataQueryArgs.IsPagingMarker(t))
			{
				top = Math.Min(t, rows);
			}
			else if (take is int k && !DataQueryArgs.IsPagingMarker(k))
			{
				take = Math.Min(k, rows);
			}
		}

		return (top, take);
	}

	/// <summary>The paging value as SQL: the literal, or the placeholder of the compiled-query slot it marks, declared now.</summary>
	private static string PagingText(SqlWriter w, int value) =>
		!DataQueryArgs.TryGetPagingSlot(value, out int slot, out int multiplierSlot)
			? value.ToString(CultureInfo.InvariantCulture)
			: w.ParameterReference(name => new SqlParameter
			{
				Name = name,
				Type = typeof(int),
				ArgumentIndex = slot,
				ArgumentTransform = multiplierSlot < 0 ? null : arguments => DataQueryArgs.ResolvePaging(value, arguments),
			});

	/// <summary>
	/// Writes the FROM operand: the entity's table, or the query's <see cref="DataQuerySource"/> rendered the way its kind
	/// dictates — the source says what it is, nothing is inferred from text.
	/// </summary>
	private void WriteFromSource(SqlWriter w, DataQuerySource? source, string tableName, string alias)
	{
		if (source is null)
		{
			w.Write(tableName);
		}
		else
		{
			source.Render(this, w);
		}

		w.Write(' ').Write(alias);
	}

	private void WriteJoins(SqlWriter w, IReadOnlyList<IJoinClause> joins, List<TableBinding> bindings)
	{
		if (!Definition.SupportsRightAndFullJoins)
		{
			foreach (IJoinClause join in joins)
			{
				if (join.JoinType is SqlJoinType.Right or SqlJoinType.Full)
				{
					throw new NotSupportedException(
						$"{Definition.Dialect} does not support '{join.JoinType}' joins. Use INNER JOIN, LEFT JOIN, or CROSS JOIN instead.");
				}
			}
		}

		for (int i = 0; i < joins.Count; i++)
		{
			IJoinClause join = joins[i];
			TableBinding binding = bindings[i + 1];
			string joinKeyword = join.JoinType switch
			{
				SqlJoinType.Inner => "INNER JOIN",
				SqlJoinType.Left => "LEFT JOIN",
				SqlJoinType.Right => "RIGHT JOIN",
				SqlJoinType.Full => "FULL OUTER JOIN",
				SqlJoinType.Cross => "CROSS JOIN",
				_ => throw new NotSupportedException($"Join type '{join.JoinType}' is not supported.")
			};

			w.Write(' ').Write(joinKeyword).Write(' ').Write(GetTableNameForType(binding.EntityType)).Write(' ').Write(binding.Alias);

			if (join.JoinType != SqlJoinType.Cross)
			{
				if (join.OnExpression is null)
				{
					throw new InvalidOperationException("Join predicate is required for non-cross joins.");
				}

				Bindings onBindings = BuildJoinBindings(join, i, bindings);
				w.Write(" ON ");
				WriteBooleanOperand(w, join.OnExpression.Body, onBindings);
			}
		}
	}

	/// <summary>Writes <c>WHERE</c> and the predicate, or nothing when the predicate is always true.</summary>
	private void WriteWhere(SqlWriter w, LambdaExpression? predicate, IReadOnlyList<TableBinding> bindings)
	{
		if (predicate is null)
		{
			return;
		}

		SqlWriter.Mark mark = w.Position;
		w.Write("\nWHERE ");
		int start = w.Length;
		WriteBooleanOperand(w, predicate.Body, BuildParameterBindings(predicate, bindings));
		if (w.SpanEquals(start, AlwaysTrue))
		{
			w.DiscardTo(mark);
		}
	}

	private void WriteGroupBy(SqlWriter w, IReadOnlyList<LambdaExpression> groupBy, IReadOnlyList<TableBinding> bindings)
	{
		if (groupBy.Count == 0)
		{
			return;
		}

		w.Write("\nGROUP BY ");
		bool first = true;
		foreach (LambdaExpression group in groupBy)
		{
			WriteExpandedColumns(w, group.Body, BuildParameterBindings(group, bindings), suffix: null, ref first);
		}
	}

	private void WriteHaving(SqlWriter w, LambdaExpression? having, IReadOnlyList<TableBinding> bindings)
	{
		if (having is null)
		{
			return;
		}

		w.Write("\nHAVING ");
		WriteBooleanOperand(w, having.Body, BuildParameterBindings(having, bindings));
	}

	private static void WriteSeparator(SqlWriter w, ref bool any, string separator)
	{
		if (any)
		{
			w.Write(separator);
		}

		any = true;
	}

	private void WriteInsert<TEntity>(SqlWriter w, IReadOnlyList<TEntity> entities, int start, int count, InsertColumn[] columns)
		where TEntity : class
	{
		_ = w.Parameters.EnsureCapacity(w.Parameters.Count + (count * columns.Length));
		var row = new StringBuilder(columns.Length * 8);
		string[] rows = new string[count];
		for (int i = 0; i < count; i++)
		{
			rows[i] = RenderInsertValues(w, entities[start + i], columns, row);
		}

		string table = GetTableName<TEntity>();
		string columnList = RenderInsertColumns(typeof(TEntity), columns);
		if (count == 1)
		{
			w.Write("INSERT INTO ").Write(table).Write(' ').Write(columnList).Write(" VALUES ").Write(rows[0]);
		}
		else
		{
			Definition.WriteInsertBatch(w, table, columnList, rows);
		}
	}

	private void WriteUpsert<TEntity>(SqlWriter w, IReadOnlyList<TEntity> entities, int start, int count, InsertColumn[] columns, string[] keyColumns)
		where TEntity : class
	{
		_ = w.Parameters.EnsureCapacity(w.Parameters.Count + (count * columns.Length));
		var row = new StringBuilder(columns.Length * 8);
		string[] rows = new string[count];
		for (int i = 0; i < count; i++)
		{
			rows[i] = RenderInsertValues(w, entities[start + i], columns, row, typedNulls: true);
		}

		var updated = new List<string>();
		var versions = new List<string>();
		foreach (InsertColumn column in columns)
		{
			DataColumnMetadata meta = column.Metadata.Columns[column.Index];
			if (meta.IsKey || keyColumns.Contains(meta.ColumnName, StringComparer.Ordinal))
			{
				continue;
			}

			// An inserted concurrency token is a [ConcurrencyCheck] version ([Timestamp] is generated, never inserted).
			(meta.IsConcurrencyToken ? versions : updated).Add(QuoteIdentifier(meta.ColumnName));
		}

		Definition.WriteUpsert(w, new SqlUpsert(
			GetTableName<TEntity>(),
			[.. columns.Select(column => QuoteIdentifier(column.Column.Name))],
			rows,
			[.. keyColumns.Select(QuoteIdentifier)],
			updated,
			versions));
	}

	/// <summary>The column names a row is matched on: the record's key, or the properties the conflict key selects.</summary>
	private static string[] UpsertKey(Type entityType, LambdaExpression? conflictKey)
	{
		DataRecordMetadata metadata = DataRecords.Get(entityType);
		IEnumerable<string> properties = conflictKey is null
			? metadata.Keys.Select(column => column.PropertyName)
			: SelectedProperties(conflictKey);
		var columns = new List<string>();
		foreach (string property in properties)
		{
			DataColumnMetadata column = metadata.Columns.FirstOrDefault(candidate => candidate.PropertyName == property)
				?? throw new InvalidOperationException($"'{property}' is not a mapped property of '{entityType.Name}'.");
			if (column.Generation != DataColumnGeneration.None)
			{
				throw new InvalidOperationException(
					$"The conflict-key column '{column.ColumnName}' is generated by the database: an upsert matches rows on values the " +
					"entity holds. Pass a conflict key naming a unique column the entity sets (x => x.Code).");
			}

			columns.Add(column.ColumnName);
		}

		return columns.Count > 0
			? [.. columns]
			: throw new InvalidOperationException($"'{entityType.Name}' has no key: mark it with [Key], or pass a conflict key.");
	}

	/// <summary>The properties a conflict key selects: <c>x =&gt; x.Code</c> or <c>x =&gt; new { x.Tenant, x.Code }</c>.</summary>
	private static IEnumerable<string> SelectedProperties(LambdaExpression selector)
	{
		Expression body = selector.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : selector.Body;
		return body switch
		{
			MemberExpression { Expression: ParameterExpression } member => [member.Member.Name],
			NewExpression creation => [.. creation.Arguments.Select(argument => argument is MemberExpression { Expression: ParameterExpression } member
				? member.Member.Name
				: throw UnsupportedConflictKey())],
			_ => throw UnsupportedConflictKey(),
		};

		static NotSupportedException UnsupportedConflictKey() =>
			new("A conflict key selects properties of the entity: x => x.Code, or x => new { x.Tenant, x.Code }.");
	}

	/// <summary>A column an INSERT writes, with the record metadata and the column index that supply its value.</summary>
	private readonly record struct InsertColumn(DataRecordMetadata Metadata, int Index, ColumnBinding Column);

	/// <summary>
	/// The columns an INSERT writes: readable and mapped, and not generated by the database — an identity, a
	/// <see cref="DatabaseGeneratedOption.Computed"/> column or a <see cref="TimestampAttribute"/> row version.
	/// </summary>
	private InsertColumn[] GetInsertColumns(Type type)
	{
		if (_insertColumnsCache.TryGetValue(type, out InsertColumn[]? cached))
		{
			return cached;
		}

		DataRecordMetadata metadata = DataRecords.Get(type);
		IReadOnlyDictionary<string, ColumnBinding> bindings = GetColumnBindingsForType(type);
		var columns = new List<InsertColumn>();
		for (int i = 0; i < metadata.Columns.Count; i++)
		{
			DataColumnMetadata column = metadata.Columns[i];
			if (column.Generation == DataColumnGeneration.None)
			{
				columns.Add(new InsertColumn(metadata, i, bindings[column.PropertyName]));
			}
		}

		return _insertColumnsCache.GetOrAdd(type, [.. columns]);
	}

	/// <summary>Renders the parenthesized column list of an INSERT, once per type.</summary>
	private string RenderInsertColumns(Type type, InsertColumn[] columns) =>
		_insertColumnListCache.TryGetValue(type, out string? list)
			? list
			: _insertColumnListCache.GetOrAdd(type, $"({string.Join(", ", columns.Select(column => QuoteIdentifier(column.Column.Name)))})");

	/// <summary>
	/// Declares one parameter per column for <paramref name="entity"/> and renders the parenthesized value list in
	/// <paramref name="row"/>, a buffer the caller reuses from row to row. A null value is the <c>NULL</c> literal, or with
	/// <paramref name="typedNulls"/> a parameter typed by its column.
	/// </summary>
	private static string RenderInsertValues(SqlWriter w, object entity, InsertColumn[] columns, StringBuilder row, bool typedNulls = false)
	{
		_ = row.Clear().Append('(');
		for (int i = 0; i < columns.Length; i++)
		{
			InsertColumn column = columns[i];
			object? value = column.Metadata.GetValueObject(entity, column.Index);

			// An upsert binds a null too, typed by its column: MERGE … VALUES types an all-NULL column int, which clashes with
			// a uniqueidentifier column on SQL Server. An enum stored by name is text; a single-byte string column is ANSI.
			string text = value is null && typedNulls
				? w.ParameterReference(name => new SqlParameter
				{
					Name = name,
					Type = column.Column.UnderlyingType.IsEnum && IsStringSqlType(column.Column.SqlTypeName) ? typeof(string) : column.Column.ClrType,
					DbType = column.Column.IsAnsi ? DbType.AnsiString : null,
				})
				: ValueText(w, CreateSqlParameter(w.NextParameterName, value, column.Column));
			_ = row.Append(i == 0 ? "" : ", ").Append(text);
		}

		return row.Append(')').ToString();
	}

	private static void ThrowIfKeyless(DataRecordMetadata metadata)
	{
		if (metadata.Keys.Count == 0)
		{
			throw new InvalidOperationException($"'{metadata.RecordType.Name}' has no key: mark its key properties with [Key] or name one 'Id'.");
		}
	}

	private static readonly bool[] KeysThenTokens = [true, false];
	private static readonly bool[] KeysOnly = [true];

	// Every key, then every concurrency token (unless withTokens is false), compared with the value the entity holds; a
	// NULL token matches IS NULL.
	private void WriteMatchByKey<TEntity>(
		SqlWriter w,
		DataRecordMetadata<TEntity> metadata,
		TEntity entity,
		IReadOnlyDictionary<string, ColumnBinding> bindings,
		bool withTokens = true)
	{
		bool any = false;
		foreach (bool keys in withTokens ? KeysThenTokens : KeysOnly)
		{
			for (int i = 0; i < metadata.Columns.Count; i++)
			{
				DataColumnMetadata column = metadata.Columns[i];
				if (keys ? !column.IsKey : column.IsKey || !column.IsConcurrencyToken)
				{
					continue;
				}

				WriteSeparator(w, ref any, " AND ");
				string name = QuoteIdentifier(column.ColumnName);
				object? value = metadata.GetValue(entity, i);
				if (value is null)
				{
					w.Write(name).Write(" IS NULL");
				}
				else
				{
					w.Write(name).Write(" = ");
					WriteValueParameter(w, value, bindings[column.PropertyName]);
				}
			}
		}
	}
}
