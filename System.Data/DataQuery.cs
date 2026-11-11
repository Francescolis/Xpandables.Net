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
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Linq.Expressions;

using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Provides factory methods for creating queries using a fluent builder pattern.
/// <example>
/// <code>
/// var query = DataQuery
///     .For&lt;Product&gt;()
///     .Where(p =&gt; p.IsActive)
///     .OrderBy(p =&gt; p.Name)
///     .Select(p =&gt; new ProductDto(p.Id, p.Name));
///     
/// await foreach (ProductDto product in repository.QueryAsync(query, cancellationToken))
/// {
///     // ...
/// }
/// </code>
/// </example>
/// </summary>
/// <remarks>
/// <para>Queries provide a type-safe, composable way to describe what to read from the database.</para>
/// </remarks>
public static class DataQuery
{
	/// <summary>
	/// Creates a new query builder for the specified entity type.
	/// </summary>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <returns>A new query builder instance.</returns>
	[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
	public static DataQueryBuilder<TData> For<TData>()
		where TData : class
		=> new(source: null);

	/// <summary>
	/// Creates a new query builder for the specified entity type, reading from
	/// <paramref name="source"/> instead of the entity's own table.
	/// </summary>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <param name="source">
	/// What to read from: <see cref="DataQuerySource.Table"/> for a table or view,
	/// <see cref="DataQuerySource.Raw(FormattableString)"/> for a table-valued function or any SQL
	/// operand, <see cref="DataQuerySource.Subquery(FormattableString)"/> or
	/// <see cref="DataQuerySource.Subquery{TData, TResult}(IDataQuery{TData, TResult})"/> for a derived table.
	/// Its columns must match the properties of <typeparamref name="TData"/>.
	/// </param>
	/// <returns>A new query builder instance.</returns>
	[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
	public static DataQueryBuilder<TData> For<TData>(DataQuerySource source)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(source);
		return new(source);
	}

	/// <summary>
	/// Compiles a query with no runtime arguments. The SQL is produced once per
	/// <see cref="IDataSqlBuilder"/> and reused on every execution.
	/// </summary>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TResult> Compile<TData, TResult>(
		Func<DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory());
	}

	/// <summary>
	/// Compiles a query with one runtime argument. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A slot can stand anywhere a scalar value can: comparisons, arithmetic, <c>string.Contains</c>,
	/// <c>StartsWith</c> and <c>EndsWith</c> patterns. An <see cref="int"/> slot can also be passed to
	/// <c>Skip</c>, <c>Take</c>, <c>Top</c> and <c>Page</c>. It cannot supply a collection for an
	/// <c>IN</c> clause.
	/// </para>
	/// <para>
	/// Every other value in the query — captured locals, <c>DateTime.UtcNow</c>, literal paging — is
	/// evaluated once, when the SQL is first produced. A slot the factory itself evaluates — kept in a
	/// local an expression captures, passed to a method, tested in a condition — holds its placeholder
	/// for ever (reported by XDQ005); a value that changes between calls is reported by XDQ006.
	/// </para>
	/// </remarks>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg">The argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg, TResult> Compile<TData, TArg, TResult>(
		Func<DataQueryArgs<TArg>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg>()), static arg => [arg], arity: 1);
	}

	/// <summary>
	/// Compiles a query whose arguments are the properties of <typeparamref name="TArgs"/>, a
	/// <c>[DataQueryArgs]</c> type of your own. Inside <paramref name="factory"/>, reading a property
	/// emits a parameter placeholder; an <see cref="int"/> property can also be passed to
	/// <c>Skip</c>, <c>Take</c>, <c>Top</c> and <c>Page</c>. At execution time <c>Bind(args)</c>
	/// reads the same properties off the instance you pass.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArgs">The argument type; its public instance properties are the slots.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	/// <exception cref="InvalidOperationException">
	/// <typeparamref name="TArgs"/> is not registered — it is neither a <c>[DataQueryArgs]</c> type
	/// compiled with the <c>Xpandables.Generators</c> package nor registered by hand — or its
	/// <see cref="IDataQueryArgs.ReadSlots"/> disagrees with the registered slot order.
	/// </exception>
	public static CompiledDataQuery<TData, TArgs, TResult> Compile<TData, TArgs, TResult>(
		Func<TArgs, DataQuery<TData, TResult>> factory)
		where TData : class
		where TArgs : IDataQueryArgs
	{
		ArgumentNullException.ThrowIfNull(factory);
		TArgs placeholder = DataQueryArgs.CreatePlaceholder<TArgs>();
		DataQueryArgs.ValidateReader(placeholder, typeof(TArgs));
		return new(factory(placeholder), static args => args.ReadSlots(), DataQueryArgs.GetSlotNames(typeof(TArgs)).Count);
	}

	/// <summary>
	/// Compiles a query with 2 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TResult> Compile<TData, TArg1, TArg2, TResult>(
		Func<DataQueryArgs<TArg1, TArg2>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2>()));
	}

	/// <summary>
	/// Compiles a query with 3 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> Compile<TData, TArg1, TArg2, TArg3, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3>()));
	}

	/// <summary>
	/// Compiles a query with 4 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3, T4}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> Compile<TData, TArg1, TArg2, TArg3, TArg4, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4>()));
	}

	/// <summary>
	/// Compiles a query with 5 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3, T4, T5}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5>()));
	}

	/// <summary>
	/// Compiles a query with 6 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6>()));
	}

	/// <summary>
	/// Compiles a query with 7 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <typeparam name="TArg7">The seventh argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7>()));
	}

	/// <summary>
	/// Compiles a query with 8 runtime arguments. Inside <paramref name="factory"/>, reading a
	/// slot of <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7, T8}"/> emits a parameter placeholder instead of a value;
	/// the value is supplied by <c>Bind</c> on the returned query.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg, TResult}(Func{DataQueryArgs{TArg}, DataQuery{TData, TResult}})" path="/remarks"/>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <typeparam name="TArg7">The seventh argument type.</typeparam>
	/// <typeparam name="TArg8">The eighth argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8>, DataQuery<TData, TResult>> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		return new(factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8>()));
	}
}

/// <summary>
/// A fluent builder for constructing queries.
/// </summary>
/// <typeparam name="TData">The type of entity to query.</typeparam>
public sealed class DataQueryBuilder<TData>
	where TData : class
{
	private readonly State _state;

	internal DataQueryBuilder(DataQuerySource? source)
		: this(new State(source, [], [], [], [], [], null, null, null, false, false))
	{
	}

	private DataQueryBuilder(State state) => _state = state;

	/// <summary>
	/// Adds a predicate to filter data, combined with any existing predicate using <c>AND</c>.
	/// </summary>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Where(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and a joined entity, combined with any existing predicate
	/// using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	/// <remarks>
	/// The joined type must have been introduced by a matching <see cref="InnerJoin{TJoin}"/>,
	/// <see cref="LeftJoin{TJoin}"/>, <see cref="RightJoin{TJoin}"/>, <see cref="FullJoin{TJoin}"/> or
	/// <see cref="CrossJoin{TJoin}"/> call, in the same order as the lambda parameters.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> Where<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and two joined entities, combined with any existing
	/// predicate using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin1">The first joined entity type.</typeparam>
	/// <typeparam name="TJoin2">The second joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Where<TJoin1, TJoin2>(Expression<Func<TData, TJoin1, TJoin2, bool>> predicate)
		where TJoin1 : class
		where TJoin2 : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and three joined entities, combined with any existing
	/// predicate using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin1">The first joined entity type.</typeparam>
	/// <typeparam name="TJoin2">The second joined entity type.</typeparam>
	/// <typeparam name="TJoin3">The third joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Where<TJoin1, TJoin2, TJoin3>(Expression<Func<TData, TJoin1, TJoin2, TJoin3, bool>> predicate)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate combined with any existing predicate using <c>OR</c>.
	/// </summary>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	/// <remarks>
	/// The <c>OR</c> applies to the whole accumulated predicate, not just the previous term:
	/// <c>.Where(a).Where(b).OrWhere(c)</c> yields <c>(a AND b) OR c</c>. Build tighter groupings inside
	/// a single lambda.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> OrWhere(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.OrElse, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and a joined entity, combined with any existing predicate
	/// using <c>OR</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>A new builder with the predicate applied.</returns>
	/// <remarks>
	/// The <c>OR</c> applies to the whole accumulated predicate. See <see cref="OrWhere(Expression{Func{TData, bool}})"/>.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> OrWhere<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
		=> AddPredicate(predicate, ExpressionType.OrElse, negate: false);

	/// <summary>
	/// Adds the negation of a predicate, combined with any existing predicate using <c>AND</c>.
	/// </summary>
	/// <param name="predicate">The filter expression to negate.</param>
	/// <returns>A new builder with the negated predicate applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> WhereNot(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: true);

	/// <summary>
	/// Adds the negation of a predicate over the base entity and a joined entity, combined with any
	/// existing predicate using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression to negate.</param>
	/// <returns>A new builder with the negated predicate applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> WhereNot<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: true);

	private DataQueryBuilder<TData> AddPredicate(
		LambdaExpression predicate,
		ExpressionType combineWith,
		bool negate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return new(_state with { Predicates = _state.Predicates.Add(new PredicateTerm(predicate, combineWith, negate)) });
	}

	/// <summary>
	/// Adds an inner join to the query.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> InnerJoin<TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		ThrowIfInvalidAlias(tableAlias);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Inner, onExpression, tableAlias);
		return new(_state with { Joins = _state.Joins.Add(join) });
	}

	/// <summary>
	/// Adds a left join to the query.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> LeftJoin<TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		ThrowIfInvalidAlias(tableAlias);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Left, onExpression, tableAlias);
		return new(_state with { Joins = _state.Joins.Add(join) });
	}

	/// <summary>
	/// Adds a right join to the query.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> RightJoin<TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		ThrowIfInvalidAlias(tableAlias);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Right, onExpression, tableAlias);
		return new(_state with { Joins = _state.Joins.Add(join) });
	}

	/// <summary>
	/// Adds a full outer join to the query.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> FullJoin<TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		ThrowIfInvalidAlias(tableAlias);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Full, onExpression, tableAlias);
		return new(_state with { Joins = _state.Joins.Add(join) });
	}

	/// <summary>
	/// Adds a cross join to the query.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> CrossJoin<TJoin>(string? tableAlias = null)
		where TJoin : class
	{
		ThrowIfInvalidAlias(tableAlias);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Cross, null, tableAlias);
		return new(_state with { Joins = _state.Joins.Add(join) });
	}

	/// <summary>
	/// Adds ascending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> OrderBy<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: false);
		return new(_state with { OrderBy = _state.OrderBy.Add(order) });
	}

	/// <summary>
	/// Adds ascending ordering by the specified property from a joined entity.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> OrderBy<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: false);
		return new(_state with { OrderBy = _state.OrderBy.Add(order) });
	}

	/// <summary>
	/// Adds descending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> OrderByDescending<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: true);
		return new(_state with { OrderBy = _state.OrderBy.Add(order) });
	}

	/// <summary>
	/// Adds descending ordering by the specified property from a joined entity.
	/// </summary>
	[Pure]
	public DataQueryBuilder<TData> OrderByDescending<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: true);
		return new(_state with { OrderBy = _state.OrderBy.Add(order) });
	}

	/// <summary>
	/// Adds additional ascending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> ThenBy<TKey>(Expression<Func<TData, TKey>> keySelector)
		=> OrderBy(keySelector);

	/// <summary>
	/// Adds additional descending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> ThenByDescending<TKey>(Expression<Func<TData, TKey>> keySelector)
		=> OrderByDescending(keySelector);

	/// <summary>
	/// Skips the specified number of data.
	/// </summary>
	/// <param name="count">The number of entities to skip.</param>
	/// <returns>A new builder with skip applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Skip(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_state.Top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Skip.");
		}

		return new(_state with { Skip = count });
	}

	/// <summary>
	/// Takes the specified number of data.
	/// </summary>
	/// <param name="count">The maximum number of entities to return.</param>
	/// <returns>A new builder with take applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Take(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_state.Top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Take.");
		}

		return new(_state with { Take = count });
	}

	/// <summary>
	/// Applies a maximum row count using the dialect-specific limit clause.
	/// </summary>
	/// <param name="count">The maximum number of entities to return.</param>
	/// <returns>A new builder with TOP applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Top(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_state.Skip.HasValue || _state.Take.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Skip, Take, or Page.");
		}

		return new(_state with { Top = count });
	}

	/// <summary>
	/// Applies paging with the specified page number and page size.
	/// </summary>
	/// <param name="pageIndex">The zero-based page index.</param>
	/// <param name="pageSize">The number of items per page.</param>
	/// <returns>A new builder with paging applied.</returns>
	/// <remarks>
	/// In a compiled query both values must come from argument slots, or neither: the offset is
	/// <c>pageIndex * pageSize</c>, and a slot multiplied by a literal has no representation. Pass
	/// the page size as an argument too, or use <c>Skip(args.Value).Take(size)</c>.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> Page(int pageIndex, int pageSize)
	{
		if (_state.Top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Page.");
		}

		ThrowIfDerivedFromMarker(pageIndex);
		ThrowIfDerivedFromMarker(pageSize);

		bool indexIsSlot = DataQueryArgs.TryGetPagingSlot(pageIndex, out int indexSlot, out _);
		bool sizeIsSlot = DataQueryArgs.TryGetPagingSlot(pageSize, out int sizeSlot, out _);

		if (indexIsSlot != sizeIsSlot)
		{
			throw new NotSupportedException(
				"Page(pageIndex, pageSize) in a compiled query needs both values from argument slots, or " +
				"neither. Pass the page size as an argument as well, or use Skip(args.Value).Take(size).");
		}

		if (indexIsSlot)
		{
			return new(_state with { Skip = DataQueryArgs.PagingProductMarker(indexSlot, sizeSlot), Take = pageSize });
		}

		ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
		ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

		long skip = (long)pageIndex * pageSize;
		if (skip > int.MaxValue)
		{
			throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, $"pageIndex * pageSize exceeds Int32.MaxValue (page size {pageSize}).");
		}

		return new(_state with { Skip = (int)skip, Take = pageSize });
	}

	/// <summary>
	/// Rejects a table alias that is not a plain identifier: the alias is written into the SQL as is.
	/// </summary>
	private static void ThrowIfInvalidAlias(string? tableAlias, [CallerArgumentExpression(nameof(tableAlias))] string? name = null)
	{
		if (tableAlias is null)
		{
			return;
		}

		bool valid = tableAlias.Length > 0
			&& (char.IsAsciiLetter(tableAlias[0]) || tableAlias[0] == '_')
			&& tableAlias.AsSpan(1).IndexOfAnyExcept(IdentifierCharacters) < 0;
		if (!valid)
		{
			throw new ArgumentException(
				$"The table alias '{tableAlias}' is not an identifier (a letter or underscore, then letters, digits or underscores).", name);
		}
	}

	private static readonly Buffers.SearchValues<char> IdentifierCharacters =
		Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

	/// <summary>
	/// Rejects a value computed, outside the expression tree, from the marker of a compiled-query argument slot.
	/// </summary>
	private static void ThrowIfDerivedFromMarker(int value)
	{
		if (DataQueryArgs.IsDerivedFromMarker(value, out int slot))
		{
			throw new InvalidOperationException(
				$"A paging value is computed from compiled-query argument slot {slot} outside the expression tree " +
				"(for example Skip(args.Offset + 1)); the arithmetic would run on a placeholder, not on the bound value. " +
				"Pass the computed value as an argument of its own.");
		}
	}

	/// <summary>
	/// Rejects a negative paging value, unless it is the marker an <see cref="int"/> argument slot
	/// of a compiled query evaluates to.
	/// </summary>
	private static void ThrowIfNegativePagingValue(int count)
	{
		ThrowIfDerivedFromMarker(count);

		if (count < 0 && !DataQueryArgs.IsPagingMarker(count))
		{
			throw new ArgumentOutOfRangeException(nameof(count), count, "The paging value must be non-negative.");
		}
	}

	/// <summary>
	/// Applies distinct to the result set.
	/// </summary>
	/// <returns>A new builder with distinct applied.</returns>
	[Pure]
	public DataQueryBuilder<TData> Distinct()
	{
		return new(_state with { IsDistinct = true });
	}

	/// <summary>
	/// Locks the rows the query reads for update and skips the rows another transaction has locked: two readers running
	/// the query at once each get rows the other did not. SQL Server writes <c>WITH (UPDLOCK, READPAST, ROWLOCK)</c>;
	/// PostgreSQL, MySQL 8 and Oracle write <c>FOR UPDATE SKIP LOCKED</c>; SQLite, which has one writer at a time, writes
	/// nothing.
	/// </summary>
	/// <returns>A new builder with the lock applied.</returns>
	/// <remarks>The locks last until the transaction ends: the repository runs such a query only inside a transaction and
	/// throws <see cref="InvalidOperationException"/> otherwise. A count or an existence test of the query takes no lock.
	/// Oracle rejects a row limit (<c>Take</c>, <c>Top</c>) with <c>FOR UPDATE</c> (ORA-02014); PostgreSQL rejects
	/// <c>DISTINCT</c>, grouping and a paged total with it.</remarks>
	[Pure]
	public DataQueryBuilder<TData> ForUpdateSkipLocked() => new(_state with { IsForUpdateSkipLocked = true });

	/// <summary>
	/// Adds a grouping expression to the query.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the grouping.</remarks>
	[Pure]
	public DataQueryBuilder<TData> GroupBy<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		return new(_state with { GroupBy = _state.GroupBy.Add(keySelector) });
	}

	/// <summary>
	/// Adds a grouping expression to the query with a joined entity.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the grouping.</remarks>
	[Pure]
	public DataQueryBuilder<TData> GroupBy<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		return new(_state with { GroupBy = _state.GroupBy.Add(keySelector) });
	}

	/// <summary>
	/// Adds a HAVING predicate applied after grouping.
	/// </summary>
	/// <remarks>
	/// You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the HAVING clause. Several calls combine
	/// with <c>AND</c>.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> Having(Expression<Func<TData, bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		return new(_state with { Having = _state.Having.Add(new PredicateTerm(predicate, ExpressionType.AndAlso, Negate: false)) });
	}

	/// <summary>
	/// Adds a HAVING predicate applied after grouping with a joined entity.
	/// </summary>
	/// <remarks>
	/// You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the HAVING clause. Several calls combine
	/// with <c>AND</c>.
	/// </remarks>
	[Pure]
	public DataQueryBuilder<TData> Having<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(predicate);
		return new(_state with { Having = _state.Having.Add(new PredicateTerm(predicate, ExpressionType.AndAlso, Negate: false)) });
	}

	/// <summary>
	/// Projects the entities to the specified result type and builds the query.
	/// </summary>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="selector">The projection expression.</param>
	/// <returns>A completed query.</returns>
	public DataQuery<TData, TResult> Select<TResult>(Expression<Func<TData, TResult>> selector)
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and a joined entity to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin, TResult>(Expression<Func<TData, TJoin, TResult>> selector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
		where TJoin6 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
		where TJoin6 : class
		where TJoin7 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
		where TJoin6 : class
		where TJoin7 : class
		where TJoin8 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TJoin9, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TJoin9, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
		where TJoin6 : class
		where TJoin7 : class
		where TJoin8 : class
		where TJoin9 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	/// <summary>
	/// Projects the entities and joined entities to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TJoin9, TJoin10, TResult>(
		Expression<Func<TData, TJoin1, TJoin2, TJoin3, TJoin4, TJoin5, TJoin6, TJoin7, TJoin8, TJoin9, TJoin10, TResult>> selector)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		where TJoin4 : class
		where TJoin5 : class
		where TJoin6 : class
		where TJoin7 : class
		where TJoin8 : class
		where TJoin9 : class
		where TJoin10 : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return Create<TResult>(selector);
	}

	// Cached per closed generic type
	private static readonly Expression<Func<TData, TData>> _identitySelector = static e => e;

	/// <summary>
	/// Builds the query returning the entity itself (identity projection).
	/// </summary>
	/// <returns>A completed query.</returns>
	public DataQuery<TData, TData> Build()
		=> Select(_identitySelector);

	private DataQuery<TData, TResult> Create<TResult>(LambdaExpression selector) =>
		new(
			_state.Source,
			Combine(_state.Predicates),
			selector,
			_state.Joins,
			_state.GroupBy,
			Combine(_state.Having),
			_state.OrderBy,
			_state.Skip,
			_state.Take,
			_state.Top,
			_state.IsDistinct,
			_state.IsForUpdateSkipLocked,
			SelectorTranslatabilityVisitor.Classify(selector));

	/// <summary>
	/// Folds the predicate terms, in call order, into one lambda: AND/OR as each call asked, the whole accumulated predicate
	/// on the left (<c>.Where(a).Where(b).OrWhere(c)</c> is <c>(a AND b) OR c</c>). The lambda takes the delegate type and
	/// parameters of the term with the most parameters; every other term's parameters are mapped onto those by position
	/// among the parameters of the same type. The delegate type is always one a caller wrote, never built at run time
	/// (Native AOT).
	/// </summary>
	private static LambdaExpression? Combine(ImmutableArray<PredicateTerm> terms)
	{
		if (terms.IsEmpty)
		{
			return null;
		}

		// The common case: one predicate, used as written.
		if (terms.Length == 1 && !terms[0].Negate)
		{
			return terms[0].Lambda;
		}

		LambdaExpression shape = terms[0].Lambda;
		foreach (PredicateTerm term in terms)
		{
			if (term.Lambda.Parameters.Count > shape.Parameters.Count)
			{
				shape = term.Lambda;
			}
		}

		ReadOnlyCollection<ParameterExpression> target = shape.Parameters;
		Expression? body = null;
		foreach (PredicateTerm term in terms)
		{
			Expression mapped = ReplaceParameters(term.Lambda.Body, MapOnto(term.Lambda, target));
			if (term.Negate)
			{
				mapped = Expression.Not(mapped);
			}

			body = body is null
				? mapped
				: term.CombineWith == ExpressionType.OrElse ? Expression.OrElse(body, mapped) : Expression.AndAlso(body, mapped);
		}

		return Expression.Lambda(shape.Type, body!, target);
	}

	/// <summary>
	/// Maps the parameters of <paramref name="lambda"/> onto <paramref name="target"/>: the first is the base entity, and
	/// each later one takes the first unused target parameter of its type.
	/// </summary>
	private static Dictionary<ParameterExpression, ParameterExpression> MapOnto(LambdaExpression lambda, ReadOnlyCollection<ParameterExpression> target)
	{
		var map = new Dictionary<ParameterExpression, ParameterExpression> { [lambda.Parameters[0]] = target[0] };
		var used = new HashSet<int>();
		for (int i = 1; i < lambda.Parameters.Count; i++)
		{
			ParameterExpression parameter = lambda.Parameters[i];
			int match = -1;
			for (int j = 1; j < target.Count; j++)
			{
				if (target[j].Type == parameter.Type && used.Add(j))
				{
					match = j;
					break;
				}
			}

			map[parameter] = match >= 0
				? target[match]
				: throw new NotSupportedException(
					"Predicates over different joined entities cannot be combined across calls: write them in one lambda, " +
					"for example Where<TJoin1, TJoin2>((x, a, b) => ...).");
		}

		return map;
	}

	private static Expression ReplaceParameters(
		Expression expression,
		IReadOnlyDictionary<ParameterExpression, ParameterExpression> replacements)
		=> new ParameterReplacer(replacements).Visit(expression);

	private sealed class ParameterReplacer(IReadOnlyDictionary<ParameterExpression, ParameterExpression> replacements)
		: ExpressionVisitor
	{
		protected override Expression VisitParameter(ParameterExpression node)
			=> replacements.TryGetValue(node, out ParameterExpression? replacement)
				? replacement
				: base.VisitParameter(node);
	}

	/// <summary>A predicate call: its lambda, how it joins the predicate accumulated so far, and whether it is negated.</summary>
	private readonly record struct PredicateTerm(LambdaExpression Lambda, ExpressionType CombineWith, bool Negate);

	/// <summary>Everything a builder holds; never modified, only copied with one part changed.</summary>
	private sealed record State(
		DataQuerySource? Source,
		ImmutableArray<PredicateTerm> Predicates,
		ImmutableArray<IJoinClause> Joins,
		ImmutableArray<LambdaExpression> GroupBy,
		ImmutableArray<PredicateTerm> Having,
		ImmutableArray<OrderClause> OrderBy,
		int? Skip,
		int? Take,
		int? Top,
		bool IsDistinct,
		bool IsForUpdateSkipLocked);
}


/// <summary>
/// An immutable query that defines how to query entities.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed record DataQuery<TData, TResult> : IDataQuery<TData, TResult>
	where TData : class
{
	/// <inheritdoc />
	public LambdaExpression? Predicate { get; }

	/// <inheritdoc />
	public LambdaExpression Selector { get; }

	/// <inheritdoc />
	public IReadOnlyList<IJoinClause> Joins { get; }

	/// <inheritdoc />
	public IReadOnlyList<LambdaExpression> GroupBy { get; }

	/// <inheritdoc />
	public LambdaExpression? Having { get; }

	/// <inheritdoc />
	public IReadOnlyList<OrderClause> OrderBy { get; }

	/// <inheritdoc />
	public int? Skip { get; }

	/// <inheritdoc />
	public int? Take { get; }

	/// <inheritdoc />
	public int? Top { get; }

	/// <inheritdoc />
	public bool IsDistinct { get; }

	/// <inheritdoc />
	public bool IsForUpdateSkipLocked { get; }

	/// <inheritdoc />
	public DataQuerySource? Source { get; }

	/// <inheritdoc />
	public SelectorEvaluation SelectorEvaluation { get; }

	internal DataQuery(
		DataQuerySource? source,
		LambdaExpression? predicate,
		LambdaExpression selector,
		ImmutableArray<IJoinClause> joins,
		ImmutableArray<LambdaExpression> groupBy,
		LambdaExpression? having,
		ImmutableArray<OrderClause> orderBy,
		int? skip,
		int? take,
		int? top,
		bool isDistinct,
		bool isForUpdateSkipLocked,
		SelectorEvaluation selectorEvaluation)
	{
		Source = source;
		Predicate = predicate;
		Selector = selector ?? throw new ArgumentNullException(nameof(selector));
		Joins = joins;
		GroupBy = groupBy;
		Having = having;
		OrderBy = orderBy;
		Skip = skip;
		Take = take;
		Top = top;
		IsDistinct = isDistinct;
		IsForUpdateSkipLocked = isForUpdateSkipLocked;
		SelectorEvaluation = selectorEvaluation;
	}
}

/// <summary>
/// Represents a join clause for a SQL query.
/// </summary>
internal sealed record JoinClause<
	TLeft,
	TRight>(
	SqlJoinType JoinType,
	LambdaExpression? OnExpression,
	string? TableAlias) : IJoinClause
	where TLeft : class
	where TRight : class
{
	
	public Type LeftType => typeof(TLeft);
	
	public Type RightType => typeof(TRight);
}

/// <summary>
/// Walks a selector expression tree to determine whether it can be fully
/// translated to SQL column projections (Server) or must be applied
/// client-side after data retrieval (Client).
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="NewExpression"/> or <see cref="MemberInitExpression"/> at the top level
/// of the selector body is translatable (it becomes the SELECT column list).
/// However, the same expression types nested inside another expression are NOT
/// translatable because SQL cannot construct objects within a SELECT column.
/// </para>
/// <para>
/// To distinguish these cases, the <see cref="Classify"/> method visits only the
/// <em>children</em> of a top-level construction. Any <c>NewExpression</c> or
/// <c>MemberInitExpression</c> encountered during child traversal triggers
/// <see cref="SelectorEvaluation.Client"/> classification.
/// </para>
/// </remarks>
file sealed class SelectorTranslatabilityVisitor : ExpressionVisitor
{
	private bool _isTranslatable = true;

	public static SelectorEvaluation Classify(LambdaExpression selector)
	{
		var visitor = new SelectorTranslatabilityVisitor();
		visitor.VisitSelectorBody(selector.Body);
		return visitor._isTranslatable ? SelectorEvaluation.Server : SelectorEvaluation.Client;
	}

	/// <summary>
	/// Visits the selector body, treating top-level <see cref="NewExpression"/> and
	/// <see cref="MemberInitExpression"/> as translatable SELECT scaffolding while
	/// checking their children for untranslatable nested constructions.
	/// </summary>
	private void VisitSelectorBody(Expression body)
	{
		// Top-level NewExpression (e.g., new Dto(p.Id, p.Name) or new { p.Id }):
		// The construction itself maps to the SELECT column list.
		// Visit only the constructor arguments for untranslatable children.
		if (body is NewExpression topNew)
		{
			foreach (Expression arg in topNew.Arguments)
			{
				// An entity as an argument (new { Order = o, o.Id }) is not a column: the SQL cannot project it.
				if (IsNonScalarParameter(arg))
				{
					_isTranslatable = false;
					return;
				}
				Visit(arg);
			}
			return;
		}

		// Top-level MemberInitExpression (e.g., new Dto { Id = p.Id, Nested = new X { } }):
		// Visit the constructor arguments and each binding value expression.
		if (body is MemberInitExpression topInit)
		{
			foreach (Expression arg in topInit.NewExpression.Arguments)
			{
				if (IsNonScalarParameter(arg))
				{
					_isTranslatable = false;
					return;
				}
				Visit(arg);
			}
			foreach (MemberBinding binding in topInit.Bindings)
			{
				if (binding is MemberAssignment assignment)
				{
					if (IsNonScalarParameter(assignment.Expression))
					{
						_isTranslatable = false;
						return;
					}
					Visit(assignment.Expression);
				}
			}
			return;
		}

		// All other expression types: visit the full tree.
		Visit(body);
	}

	public override Expression? Visit(Expression? node)
	{
		if (!_isTranslatable)
		{
			return node;
		}

		return base.Visit(node);
	}

	protected override Expression VisitNew(NewExpression node)
	{
		// Nested object construction cannot be translated to SQL.
		_isTranslatable = false;
		return node;
	}

	protected override Expression VisitMemberInit(MemberInitExpression node)
	{
		// Nested object initialization cannot be translated to SQL.
		_isTranslatable = false;
		return node;
	}

	protected override Expression VisitMethodCall(MethodCallExpression node)
	{
		if (!IsKnownSqlMethod(node))
		{
			_isTranslatable = false;
			return node;
		}

		return base.VisitMethodCall(node);
	}

	private static bool IsNonScalarParameter(Expression expression)
	{
		if (expression is not ParameterExpression param)
		{
			return false;
		}

		return !ScalarTypes.IsScalar(param.Type);
	}

	protected override Expression VisitInvocation(InvocationExpression node)
	{
		_isTranslatable = false;
		return node;
	}

	private static bool IsKnownSqlMethod(MethodCallExpression mc)
	{
		// Sql aggregate marker methods (Count, Sum, Avg, Min, Max, CountDistinct)
		if (mc.Method.DeclaringType == typeof(SqlFunctions))
		{
			return true;
		}

		if (mc.Method.DeclaringType == typeof(string))
		{
			return mc.Method.Name is "Contains" or "StartsWith" or "EndsWith"
				or "Equals" or "ToLower" or "ToLowerInvariant" or "ToUpper" or "ToUpperInvariant"
				or "Trim" or "TrimStart" or "TrimEnd" or "Substring" or "Replace" or "IndexOf"
				or "Concat" or "IsNullOrEmpty" or "IsNullOrWhiteSpace";
		}

		if (mc.Method.Name == "Equals" && mc.Object is not null && mc.Arguments.Count == 1)
		{
			return true;
		}

		if (mc.Method.Name == "GetValueOrDefault"
			&& mc.Object is not null
			&& Nullable.GetUnderlyingType(mc.Object.Type) is not null)
		{
			return true;
		}

		if (mc.Method.Name == "Contains" && mc.Method.DeclaringType != typeof(string))
		{
			return true;
		}

		return false;
	}
}
