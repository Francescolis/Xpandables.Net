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
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace System.Data;

/// <summary>
/// A query of any data and result: what <see cref="IDataRepository{TData}.QueryAsync(CancellationToken, IDataQuery[])"/>
/// reads several of at once. Every <see cref="IDataQuery{TData, TResult}"/> is one.
/// </summary>
public interface IDataQuery
{
	// Calls the visitor with the query's own data and result types, without reflection.
	internal TReturn Accept<TReturn>(IDataQueryVisitor<TReturn> visitor);
}

/// <summary>What <see cref="IDataQuery"/> calls back with its data and result types.</summary>
internal interface IDataQueryVisitor<out TReturn>
{
	TReturn Visit<TData, TResult>(IDataQuery<TData, TResult> query)
		where TData : class;
}

/// <summary>
/// Defines a query over data with SQL-specific filtering, joins, grouping, sorting, and paging.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
/// <remarks>
/// <para>Use <see cref="DataQuery.For{TEntity}()"/> to create queries using a fluent builder pattern.</para>
/// </remarks>
public interface IDataQuery<TData, TResult> : IDataQuery
	where TData : class
{
	[SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "The dispatch is the library's own: it is internal by design.")]
	TReturn IDataQuery.Accept<TReturn>(IDataQueryVisitor<TReturn> visitor) => visitor.Visit(this);

	/// <summary>
	/// Gets the predicate expression to filter data.
	/// </summary>
	/// <remarks>When <see langword="null"/>, no filtering is applied.</remarks>
	LambdaExpression? Predicate { get; }

	/// <summary>
	/// Gets the projection expression to transform data into results.
	/// </summary>
	LambdaExpression Selector { get; }

	/// <summary>
	/// Gets the join clauses to apply in the query.
	/// </summary>
	IReadOnlyList<IJoinClause> Joins { get; }

	/// <summary>
	/// Gets the grouping expressions to apply to the query.
	/// </summary>
	IReadOnlyList<LambdaExpression> GroupBy { get; }

	/// <summary>
	/// Gets the HAVING predicate applied after grouping.
	/// </summary>
	LambdaExpression? Having { get; }

	/// <summary>
	/// Gets the collection of ordering clauses.
	/// </summary>
	IReadOnlyList<OrderClause> OrderBy { get; }

	/// <summary>
	/// Gets the number of data to skip.
	/// </summary>
	/// <remarks>When <see langword="null"/>, no skipping is applied.</remarks>
	int? Skip { get; }

	/// <summary>
	/// Gets the maximum number of data to return.
	/// </summary>
	/// <remarks>When <see langword="null"/>, no limit is applied.</remarks>
	int? Take { get; }

	/// <summary>
	/// Gets the maximum number of rows to return.
	/// </summary>
	/// <remarks>When <see langword="null"/>, no limit is applied.</remarks>
	int? Top { get; }

	/// <summary>
	/// Gets a value indicating whether to apply distinct to the result.
	/// </summary>
	bool IsDistinct { get; }

	/// <summary>
	/// Gets whether the read locks the rows it returns for update and skips the rows another transaction has locked
	/// (<see cref="DataQueryBuilder{TData}.ForUpdateSkipLocked"/>).
	/// </summary>
	bool IsForUpdateSkipLocked { get; }

	/// <summary>
	/// Gets the <c>FROM</c> source replacing the table derived from <typeparamref name="TData"/>,
	/// or <see langword="null"/> to read the entity's own table.
	/// </summary>
	/// <remarks>
	/// A source states what it is — a quoted table or view, SQL kept as written with its values
	/// parameterised, or a derived table — so the builder renders it without inspecting any text.
	/// Its columns must match the properties of <typeparamref name="TData"/> (by name, or by
	/// <see cref="System.ComponentModel.DataAnnotations.Schema.ColumnAttribute"/>). UPDATE and DELETE
	/// require the entity's own table and reject a query that has a source.
	/// </remarks>
	DataQuerySource? Source { get; }

	/// <summary>
	/// Gets a value indicating how the selector expression is evaluated.
	/// </summary>
	/// <remarks>
	/// When <see cref="SelectorEvaluation.Server"/>, the selector is translated to SQL column projections.
	/// When <see cref="SelectorEvaluation.Client"/>, all mapped columns are selected and the
	/// selector is applied in memory after reading from the database.
	/// </remarks>
	SelectorEvaluation SelectorEvaluation { get; }
}

/// <summary>
/// Specifies how a selector expression is evaluated during query execution.
/// </summary>
public enum SelectorEvaluation
{
	/// <summary>
	/// The evaluation mode is determined automatically by inspecting the expression tree.
	/// Translatable expressions are evaluated server-side; untranslatable ones client-side.
	/// </summary>
	Auto = 0,

	/// <summary>
	/// The selector is translated into SQL column projections and evaluated by the database server.
	/// </summary>
	Server = 1,

	/// <summary>
	/// All mapped columns are selected and the selector is applied client-side after data retrieval.
	/// Use this for selectors containing method calls, extension methods, or complex transformations
	/// that cannot be translated to SQL.
	/// </summary>
	Client = 2
}

/// <summary>
/// Specifies the join type to apply.
/// </summary>
public enum SqlJoinType
{
	/// <summary>
	/// Represents an inner join.
	/// </summary>
	Inner,
	/// <summary>
	/// Represents a left join.
	/// </summary>
	Left,
	/// <summary>
	/// Represents a right join.
	/// </summary>
	Right,
	/// <summary>
	/// Represents a full outer join.
	/// </summary>
	Full,
	/// <summary>
	/// Represents a cross join.
	/// </summary>
	Cross
}

/// <summary>
/// Represents a join clause for a SQL query.
/// </summary>
public interface IJoinClause
{
	/// <summary>
	/// Gets the left side entity type of the join.
	/// </summary>
	
	Type LeftType { get; }

	/// <summary>
	/// Gets the right side entity type of the join.
	/// </summary>
	
	Type RightType { get; }

	/// <summary>
	/// Gets the join type.
	/// </summary>
	SqlJoinType JoinType { get; }

	/// <summary>
	/// Gets the join predicate expression.
	/// </summary>
	LambdaExpression? OnExpression { get; }

	/// <summary>
	/// Gets the optional table alias.
	/// </summary>
	string? TableAlias { get; }
}

/// <summary>
/// Represents an ordering clause for SQL queries.
/// </summary>
public readonly record struct OrderClause(LambdaExpression KeySelector, bool Descending);
