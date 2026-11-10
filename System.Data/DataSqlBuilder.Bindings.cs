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
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Text.RegularExpressions;

using Bindings = System.Collections.Generic.IReadOnlyDictionary<System.Linq.Expressions.ParameterExpression, System.Data.TableBinding>;

namespace System.Data;

/// <summary>A table of a statement: the CLR type it maps, its SQL alias and its columns.</summary>
/// <param name="EntityType">The CLR type represented by the binding.</param>
/// <param name="Alias">The SQL alias of the table (empty in UPDATE and DELETE).</param>
/// <param name="Columns">The mapped columns, by property name.</param>
internal sealed record TableBinding(Type EntityType, string Alias, IReadOnlyDictionary<string, ColumnBinding> Columns);

/// <summary>The CLR and database metadata of a mapped property.</summary>
/// <param name="Name">The database column name.</param>
/// <param name="ClrType">The CLR type of the column's values: the property type, or the primitive of a data value.</param>
/// <param name="SqlTypeName">The database type name from <see cref="ColumnAttribute.TypeName"/>, if any.</param>
/// <param name="IsNullable">Whether the column can hold <c>NULL</c>. Consumed only by
/// <see cref="NullSemantics.CSharp"/>. Defaults to <see langword="true"/>, which over-expands
/// comparisons rather than silently dropping rows.</param>
/// <param name="ValueType">The data value the property holds, or <see langword="null"/>.</param>
/// <param name="IsAnsi">Whether a string column stores single-byte text: its values bind as <see cref="DbType.AnsiString"/>.</param>
internal sealed record ColumnBinding(string Name, Type ClrType, string? SqlTypeName, bool IsNullable = true, Type? ValueType = null, bool IsAnsi = false)
{
	/// <summary>The column's type without its nullable wrapper.</summary>
	public Type UnderlyingType { get; } = Nullable.GetUnderlyingType(ClrType) ?? ClrType;
}

public partial class DataSqlBuilder
{
	private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, string>> _columnMappingsCache = new();
	private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, ColumnBinding>> _columnBindingsCache = new();

	private static readonly Regex _existingAlias = new(
		@"\s+AS\s+(\[[^\]]*\]|""[^""]*""|`[^`]*`|\w+)$",
		RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	/// <summary>Gets the column name of each mapped property of <typeparamref name="TEntity"/>, by property name.</summary>
	/// <typeparam name="TEntity">A data record.</typeparam>
	/// <returns>The column names, by property name.</returns>
	[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance API of the builder, like its other members; the mapping does not depend on the dialect.")]
	public IReadOnlyDictionary<string, string> GetColumnMappings<TEntity>()
		where TEntity : class =>
		_columnMappingsCache.GetOrAdd(typeof(TEntity), _ => BuildColumnMappings<TEntity>());

	/// <summary>Gets the quoted, schema-qualified table name of <typeparamref name="TEntity"/>.</summary>
	/// <typeparam name="TEntity">A data record.</typeparam>
	/// <returns>The table name.</returns>
	public string GetTableName<TEntity>()
		where TEntity : class =>
		GetTableNameForType(typeof(TEntity));

	private static Dictionary<string, string> BuildColumnMappings<TEntity>()
		where TEntity : class
	{
		var mappings = new Dictionary<string, string>();
		foreach (DataColumnMetadata column in DataRecords.Get<TEntity>().Columns)
		{
			mappings[column.PropertyName] = column.ColumnName;
		}

		return mappings;
	}

	// The record's generated metadata: [NotMapped] properties are already left out, [Column] names and type names and the
	// nullability (annotations and [Required]) were read at compile time.
	private static Dictionary<string, ColumnBinding> BuildColumnBindingsFromType(Type type)
	{
		var mappings = new Dictionary<string, ColumnBinding>();
		foreach (DataColumnMetadata column in DataRecords.Get(type).Columns)
		{
			mappings[column.PropertyName] = new(column.ColumnName, column.ClrType, column.SqlTypeName, column.IsNullable, column.ValueType, IsAnsi(column));
		}

		return mappings;
	}

	/// <summary>
	/// A text column stored as single-byte text: a string, or an enum stored under its name, in a column declared
	/// <c>varchar</c>/<c>char</c> by its <c>[Column(TypeName)]</c> or marked <c>[Unicode(false)]</c>.
	/// </summary>
	private static bool IsAnsi(DataColumnMetadata column)
	{
		Type type = Nullable.GetUnderlyingType(column.ClrType) ?? column.ClrType;
		if (type != typeof(string) && !(type.IsEnum && IsStringSqlType(column.SqlTypeName)))
		{
			return false;
		}

		return !column.IsUnicode
			|| (column.SqlTypeName?.TrimStart() is { } name
				&& (name.StartsWith("varchar", StringComparison.OrdinalIgnoreCase) || name.StartsWith("char", StringComparison.OrdinalIgnoreCase)));
	}

	private static IReadOnlyDictionary<string, ColumnBinding> GetColumnBindingsForType(Type entityType)
	{
		if (_columnBindingsCache.TryGetValue(entityType, out IReadOnlyDictionary<string, ColumnBinding>? cached))
		{
			return cached;
		}

		return _columnBindingsCache.GetOrAdd(entityType, BuildColumnBindingsFromType(entityType));
	}

	private string GetTableNameForType(Type entityType) =>
		_tableNameCache.TryGetValue(entityType, out string? name)
			? name
			: _tableNameCache.GetOrAdd(entityType, static (type, definition) =>
			{
				DataRecordMetadata metadata = DataRecords.Get(type);
				return definition.QualifyTable(metadata.Schema, metadata.Table);
			}, Definition);

	/// <summary>Builds the table bindings of the base entity and the joined entities.</summary>
	private static List<TableBinding> BuildTableBindings<TEntity, TResult>(
		IDataQuery<TEntity, TResult> query,
		IReadOnlyDictionary<string, ColumnBinding> baseColumns)
		where TEntity : class
	{
		var bindings = new List<TableBinding>(query.Joins.Count + 1) { new(typeof(TEntity), "t0", baseColumns) };
		if (query.Joins.Count == 0)
		{
			return bindings;
		}

		var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "t0" };
		for (int i = 0; i < query.Joins.Count; i++)
		{
			IJoinClause join = query.Joins[i];
			string alias = join.TableAlias ?? $"t{i + 1}";
			if (!aliases.Add(alias))
			{
				throw new ArgumentException(
					$"The table alias '{alias}' is used twice in the query; every joined table needs its own alias.",
					nameof(query));
			}

			bindings.Add(new TableBinding(join.RightType, alias, GetColumnBindingsForType(join.RightType)));
		}

		return bindings;
	}

	/// <summary>Maps the parameters of a lambda to table bindings.</summary>
	private static Dictionary<ParameterExpression, TableBinding> BuildParameterBindings(
		LambdaExpression expression,
		IReadOnlyList<TableBinding> bindings,
		IJoinClause? join = null)
	{
		var map = new Dictionary<ParameterExpression, TableBinding>();

		if (join != null && expression.Parameters.Count == 2)
		{
			TableBinding? leftBinding = bindings.FirstOrDefault(b => b.EntityType == join.LeftType);
			TableBinding? rightBinding = bindings.FirstOrDefault(b => b.EntityType == join.RightType);

			if (leftBinding != null && rightBinding != null)
			{
				map[expression.Parameters[0]] = leftBinding;
				map[expression.Parameters[1]] = rightBinding;
				return map;
			}
		}

		if (expression.Parameters.Count > bindings.Count)
		{
			throw new InvalidOperationException("Not enough bindings available to map expression parameters.");
		}

		for (int i = 0; i < expression.Parameters.Count; i++)
		{
			ParameterExpression param = expression.Parameters[i];
			Type paramType = param.Type;

			// The first parameter is always the base entity (bindings[0]).
			if (i == 0)
			{
				map[param] = bindings[0];
				continue;
			}

			// A parameter in the same position as a binding of its type is that binding (join order): this is what lets a
			// self-join tell its two sides apart. Otherwise resolve by type.
			if (i < bindings.Count && bindings[i].EntityType == paramType)
			{
				map[param] = bindings[i];
				continue;
			}

			TableBinding[] candidates = [.. bindings.Where(b => b.EntityType == paramType)];

			map[param] = candidates.Length switch
			{
				1 => candidates[0],
				0 => throw new InvalidOperationException(
					$"No table binding found for parameter '{param.Name}' of type '{paramType.Name}'."),
				_ => throw new InvalidOperationException(
					$"Ambiguous table binding for parameter '{param.Name}' of type '{paramType.Name}'. " +
					$"Multiple joins reference the same entity type. Self-join GROUP BY/ORDER BY with multiple parameters is not supported.")
			};
		}

		return map;
	}

	/// <summary>
	/// Maps the two parameters of the <c>ON</c> predicate of the join at <paramref name="joinIndex"/>: the right side is that
	/// join's own table, the left side the query's root table. Resolving by position, not by type alone, keeps the sides of
	/// a self-join apart.
	/// </summary>
	private static Dictionary<ParameterExpression, TableBinding> BuildJoinBindings(
		IJoinClause join,
		int joinIndex,
		List<TableBinding> bindings)
	{
		LambdaExpression on = join.OnExpression ?? throw new InvalidOperationException("Join predicate is required for non-cross joins.");

		if (on.Parameters.Count != 2)
		{
			return BuildParameterBindings(on, bindings, join);
		}

		// The first parameter of every ON predicate is the query's root entity: a later join of the root's type (a
		// self-join) must not capture the joins that follow it.
		TableBinding left = bindings[0].EntityType == join.LeftType
			? bindings[0]
			: throw new InvalidOperationException(
				$"The join to '{join.RightType.Name}' starts from '{join.LeftType.Name}', which is not the query's root entity.");

		return new Dictionary<ParameterExpression, TableBinding>
		{
			[on.Parameters[0]] = left,
			[on.Parameters[1]] = bindings[joinIndex + 1],
		};
	}

	/// <summary>Resolves a member expression to a qualified SQL column.</summary>
	private string ResolveMemberColumn(MemberExpression member, Bindings bindings)
	{
		if (member.Expression is not ParameterExpression parameter)
		{
			throw new InvalidOperationException("Member expressions must target a query parameter.");
		}

		if (!bindings.TryGetValue(parameter, out TableBinding? binding))
		{
			throw new InvalidOperationException("Parameter binding could not be resolved.");
		}

		string propertyName = member.Member.Name;
		if (!binding.Columns.TryGetValue(propertyName, out ColumnBinding? column))
		{
			throw new InvalidOperationException($"Property '{propertyName}' is not mapped to a column.");
		}

		return ColumnReference(binding, column.Name);
	}

	/// <summary>The column <paramref name="column"/> of <paramref name="binding"/>'s table, quoted, and qualified by its
	/// alias when it has one.</summary>
	private string ColumnReference(TableBinding binding, string column) =>
		string.IsNullOrEmpty(binding.Alias) ? QuoteIdentifier(column) : QualifyColumn(binding.Alias, column);

	/// <summary>
	/// Resolves an expression to a qualified, quoted column reference when it denotes a mapped column of a query parameter,
	/// looking through the wrappers <see cref="UnwrapToColumnAccess"/> removes.
	/// </summary>
	private bool TryResolveColumnReference(Expression expression, Bindings bindings, [NotNullWhen(true)] out string? column)
	{
		column = null;

		if (UnwrapToColumnAccess(expression) is not MemberExpression { Expression: ParameterExpression parameter } member
			|| !bindings.TryGetValue(parameter, out TableBinding? binding)
			|| !binding.Columns.TryGetValue(member.Member.Name, out ColumnBinding? mapped))
		{
			return false;
		}

		column = ColumnReference(binding, mapped.Name);
		return true;
	}

	private static ColumnBinding? TryGetColumnBinding(Expression expression, Bindings bindings)
	{
		Expression unwrapped = UnwrapToColumnAccess(expression);
		if (unwrapped is MemberExpression { Expression: ParameterExpression parameter } member
			&& bindings.TryGetValue(parameter, out TableBinding? binding)
			&& binding.Columns.TryGetValue(member.Member.Name, out ColumnBinding? column))
		{
			return column;
		}

		return null;
	}

	/// <summary>Writes a SELECT projection expression with an optional alias.</summary>
	private void WriteSelectColumnExpression(SqlWriter w, Expression expression, Bindings bindings, string? columnAlias)
	{
		if (expression is MemberExpression member)
		{
			w.Write(ResolveMemberColumn(member, bindings));
		}
		else
		{
			WriteExpression(w, expression, bindings);
		}

		if (!string.IsNullOrWhiteSpace(columnAlias))
		{
			w.Write(" AS ").Write(QuoteIdentifier(columnAlias));
		}
	}

	/// <summary>Writes the SELECT column list of a selector.</summary>
	private void WriteSelectColumns(SqlWriter w, LambdaExpression selector, Bindings bindings, SelectorEvaluation evaluation)
	{
		// Client-side evaluation: select all mapped columns and let the mapper apply the projection.
		if (evaluation == SelectorEvaluation.Client)
		{
			WriteAllColumns(w, bindings);
			return;
		}

		// Server-side evaluation: translate the selector to SQL column projections.
		if (selector.Body is ParameterExpression parameter && bindings.TryGetValue(parameter, out TableBinding? binding))
		{
			WriteBindingColumns(w, binding, first: true);
			return;
		}

		if (selector.Body is MemberExpression memberExpr && memberExpr.Expression is ParameterExpression)
		{
			w.Write(ResolveMemberColumn(memberExpr, bindings));
			return;
		}

		if (selector.Body is NewExpression newExpr && newExpr.Arguments.Count > 0)
		{
			for (int i = 0; i < newExpr.Arguments.Count; i++)
			{
				if (i > 0)
				{
					w.Write(", ");
				}

				WriteSelectColumnExpression(w, newExpr.Arguments[i], bindings, newExpr.Members?[i].Name);
			}

			return;
		}

		if (selector.Body is MemberInitExpression memberInit
			&& memberInit.NewExpression.Arguments.Count + memberInit.Bindings.OfType<MemberAssignment>().Count() > 0)
		{
			bool first = true;

			// Constructor argument columns (e.g., new Dto(o.Id) { Name = o.Name }).
			for (int i = 0; i < memberInit.NewExpression.Arguments.Count; i++)
			{
				string? alias = memberInit.NewExpression.Members?[i].Name
					?? memberInit.NewExpression.Constructor?.GetParameters()[i].Name;
				WriteSeparator(w, ref first);
				WriteSelectColumnExpression(w, memberInit.NewExpression.Arguments[i], bindings, alias);
			}

			foreach (MemberAssignment assignment in memberInit.Bindings.OfType<MemberAssignment>())
			{
				if (assignment.Expression is ParameterExpression param && bindings.TryGetValue(param, out TableBinding? table))
				{
					// Expand all columns for this entity parameter.
					if (table.Columns.Count > 0)
					{
						WriteSeparator(w, ref first);
						WriteBindingColumns(w, table, first: true);
					}
				}
				else
				{
					WriteSeparator(w, ref first);
					WriteSelectColumnExpression(w, assignment.Expression, bindings, assignment.Member.Name);
				}
			}

			return;
		}

		WriteExpression(w, selector.Body, bindings);

		static void WriteSeparator(SqlWriter w, ref bool first)
		{
			if (!first)
			{
				w.Write(", ");
			}

			first = false;
		}
	}

	/// <summary>
	/// The start ordinal of each binding's columns in <see cref="WriteAllColumns"/>, which lists them binding by binding in
	/// selector-parameter order.
	/// </summary>
	private static int[] ClientProjectionLayout(Bindings bindings)
	{
		int[] starts = new int[bindings.Count];
		int next = 0;
		int index = 0;
		foreach (TableBinding binding in bindings.Values)
		{
			starts[index++] = next;
			next += binding.Columns.Count;
		}

		return starts;
	}

	/// <summary>Writes every mapped column of every table binding, for client-side selector evaluation.</summary>
	private void WriteAllColumns(SqlWriter w, Bindings bindings)
	{
		bool first = true;
		foreach (TableBinding binding in bindings.Values)
		{
			first = WriteBindingColumns(w, binding, first);
		}
	}

	private bool WriteBindingColumns(SqlWriter w, TableBinding binding, bool first)
	{
		foreach (ColumnBinding column in binding.Columns.Values)
		{
			if (!first)
			{
				w.Write(", ");
			}

			first = false;
			w.Write(ColumnReference(binding, column.Name));
		}

		return first;
	}

	/// <summary>
	/// Names every column of a derived table <c>c0</c>, <c>c1</c>… SQL Server requires a derived table's columns to be named
	/// and unique; an expression, or the same column read from two joined tables, is neither.
	/// </summary>
	private static string NameDerivedColumns(string columns)
	{
		var named = new List<string>();
		int depth = 0;
		int start = 0;
		char quote = '\0';
		for (int i = 0; i <= columns.Length; i++)
		{
			char c = i < columns.Length ? columns[i] : ',';
			if (quote != '\0')
			{
				quote = c == quote ? '\0' : quote;
				continue;
			}

			switch (c)
			{
				case '\'' or '"' or '`':
					quote = c;
					break;
				case '[':
					quote = ']';
					break;
				case '(':
					depth++;
					break;
				case ')':
					depth--;
					break;
				case ',' when depth == 0:
					string column = _existingAlias.Replace(columns[start..i].Trim(), string.Empty);
					named.Add($"{column} AS c{named.Count}");
					start = i + 1;
					break;
			}
		}

		return string.Join(", ", named);
	}

	private static string FormatColumnList(string columns)
		=> columns.Contains(", ", StringComparison.Ordinal)
			? columns.Replace(", ", ",\n    ", StringComparison.Ordinal)
			: columns;

	/// <summary>
	/// Writes an expression as one or more SQL columns, each followed by <paramref name="suffix"/> and separated by commas.
	/// A <see cref="NewExpression"/> (an anonymous type) is flattened to its arguments.
	/// </summary>
	private void WriteExpandedColumns(SqlWriter w, Expression expression, Bindings bindings, string? suffix, ref bool first)
	{
		if (expression is NewExpression newExpr)
		{
			foreach (Expression argument in newExpr.Arguments)
			{
				WriteSeparator(w, ref first);
				WriteExpression(w, argument, bindings);
				WriteSuffix(w, suffix);
			}

			return;
		}

		WriteSeparator(w, ref first);
		if (expression is MemberExpression { Expression: ParameterExpression } member)
		{
			w.Write(ResolveMemberColumn(member, bindings));
		}
		else
		{
			WriteExpression(w, expression, bindings);
		}

		WriteSuffix(w, suffix);

		static void WriteSeparator(SqlWriter w, ref bool first)
		{
			if (!first)
			{
				w.Write(", ");
			}

			first = false;
		}

		static void WriteSuffix(SqlWriter w, string? suffix)
		{
			if (suffix is not null)
			{
				w.Write(suffix);
			}
		}
	}

	/// <summary>Writes one SET clause of an UPDATE.</summary>
	private void WriteSetClause<TEntity>(SqlWriter w, IDataPropertyUpdate<TEntity> update, IReadOnlyList<TableBinding> bindings)
		where TEntity : class
	{
		if (update.PropertyExpression.Body is not MemberExpression memberExpr)
		{
			throw new NotSupportedException($"Unsupported property expression: {update.PropertyExpression}");
		}

		Dictionary<ParameterExpression, TableBinding> propBindings = BuildParameterBindings(update.PropertyExpression, bindings);
		string quotedColumn = ResolveMemberColumn(memberExpr, propBindings);
		ColumnBinding targetColumn = propBindings[update.PropertyExpression.Parameters[0]].Columns[memberExpr.Member.Name];

		w.Write(quotedColumn).Write(" = ");
		if (update.IsConstant)
		{
			WriteValueParameter(w, ExtractConstantValue(update.ValueExpression), targetColumn);
			return;
		}

		// The target column types the value as it types a constant: an enum stored as text, a data value, and a
		// compiled-update argument slot all bind like the column they are written to.
		if (update.ValueExpression is LambdaExpression lambda)
		{
			WriteExpression(w, lambda.Body, BuildParameterBindings(lambda, bindings), targetColumn);
			return;
		}

		// Non-lambda expressions (e.g. a constant expression wrapped directly).
		WriteExpression(w, update.ValueExpression, propBindings);
	}
}
