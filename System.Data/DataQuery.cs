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
using System.Diagnostics.CodeAnalysis;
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
/// var products = await repository.QueryAsync(query, cancellationToken);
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
	public static DataQueryBuilder<TData> For<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>()
		where TData : class
		=> new(
			source: null,
			predicate: null,
			joins: [],
			groupBy: [],
			having: null,
			orderBy: [],
			skip: null,
			take: null,
			top: null,
			isDistinct: false);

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
	public static DataQueryBuilder<TData> For<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>(DataQuerySource source)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(source);
		return new(
			source: source,
			predicate: null,
			joins: [],
			groupBy: [],
			having: null,
			orderBy: [],
			skip: null,
			take: null,
			top: null,
			isDistinct: false);
	}

	/// <summary>
	/// Compiles a query with no runtime arguments. The SQL is produced once per
	/// <see cref="IDataSqlBuilder"/> and reused on every execution.
	/// </summary>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>(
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
	/// evaluated once, when the SQL is first produced.
	/// </para>
	/// </remarks>
	/// <typeparam name="TData">The type of data to query.</typeparam>
	/// <typeparam name="TArg">The argument type.</typeparam>
	/// <typeparam name="TResult">The type of the projected result.</typeparam>
	/// <param name="factory">Builds the query from the argument placeholders. It runs once, now.</param>
	/// <returns>The compiled query; keep it in a static field and bind it at execution time.</returns>
	public static CompiledDataQuery<TData, TArg, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, TResult>(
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
	public static CompiledDataQuery<TData, TArgs, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArgs, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult>(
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
	public static CompiledDataQuery<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> Compile<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult>(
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
public sealed class DataQueryBuilder<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData>
	where TData : class
{
	private readonly DataQuerySource? _source;
	private LambdaExpression? _predicate;
	private readonly List<IJoinClause> _joins;
	private readonly List<LambdaExpression> _groupBy;
	private LambdaExpression? _having;
	private readonly List<OrderClause> _orderBy;
	private int? _skip;
	private int? _take;
	private int? _top;
	private bool _isDistinct;

	internal DataQueryBuilder(
		DataQuerySource? source,
		LambdaExpression? predicate,
		List<IJoinClause> joins,
		List<LambdaExpression> groupBy,
		LambdaExpression? having,
		List<OrderClause> orderBy,
		int? skip,
		int? take,
		int? top,
		bool isDistinct)
	{
		_source = source;
		_predicate = predicate;
		_joins = joins;
		_groupBy = groupBy;
		_having = having;
		_orderBy = orderBy;
		_skip = skip;
		_take = take;
		_top = top;
		_isDistinct = isDistinct;
	}

	/// <summary>
	/// Adds a predicate to filter data, combined with any existing predicate using <c>AND</c>.
	/// </summary>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>The same builder with the predicate applied.</returns>
	public DataQueryBuilder<TData> Where(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and a joined entity, combined with any existing predicate
	/// using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>The same builder with the predicate applied.</returns>
	/// <remarks>
	/// <para>The joined type must have been introduced by a matching <see cref="InnerJoin{TJoin}"/>,
	/// <see cref="LeftJoin{TJoin}"/>, <see cref="RightJoin{TJoin}"/>, <see cref="FullJoin{TJoin}"/> or
	/// <see cref="CrossJoin{TJoin}"/> call, in the same order as the lambda parameters.</para>
	/// <para>Predicates are combined into one lambda whose delegate type is that of the predicate naming every
	/// joined entity involved. Two predicates over different joined entities (<c>Where&lt;A&gt;</c> then
	/// <c>Where&lt;B&gt;</c>) have no such predicate: their combination builds a delegate type at run time, which
	/// throws <see cref="NotSupportedException"/> where dynamic code is not supported (native AOT). Write them as
	/// one lambda over both (<c>Where&lt;A, B&gt;</c>).</para>
	/// </remarks>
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
	/// <returns>The same builder with the predicate applied.</returns>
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
	/// <returns>The same builder with the predicate applied.</returns>
	public DataQueryBuilder<TData> Where<TJoin1, TJoin2, TJoin3>(Expression<Func<TData, TJoin1, TJoin2, TJoin3, bool>> predicate)
		where TJoin1 : class
		where TJoin2 : class
		where TJoin3 : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: false);

	/// <summary>
	/// Adds a predicate combined with any existing predicate using <c>OR</c>.
	/// </summary>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>The same builder with the predicate applied.</returns>
	/// <remarks>
	/// The <c>OR</c> applies to the whole accumulated predicate, not just the previous term:
	/// <c>.Where(a).Where(b).OrWhere(c)</c> yields <c>(a AND b) OR c</c>. Build tighter groupings inside
	/// a single lambda.
	/// </remarks>
	public DataQueryBuilder<TData> OrWhere(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.OrElse, negate: false);

	/// <summary>
	/// Adds a predicate over the base entity and a joined entity, combined with any existing predicate
	/// using <c>OR</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression.</param>
	/// <returns>The same builder with the predicate applied.</returns>
	/// <remarks>
	/// The <c>OR</c> applies to the whole accumulated predicate. See <see cref="OrWhere(Expression{Func{TData, bool}})"/>.
	/// </remarks>
	public DataQueryBuilder<TData> OrWhere<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
		=> AddPredicate(predicate, ExpressionType.OrElse, negate: false);

	/// <summary>
	/// Adds the negation of a predicate, combined with any existing predicate using <c>AND</c>.
	/// </summary>
	/// <param name="predicate">The filter expression to negate.</param>
	/// <returns>The same builder with the negated predicate applied.</returns>
	public DataQueryBuilder<TData> WhereNot(Expression<Func<TData, bool>> predicate)
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: true);

	/// <summary>
	/// Adds the negation of a predicate over the base entity and a joined entity, combined with any
	/// existing predicate using <c>AND</c>.
	/// </summary>
	/// <typeparam name="TJoin">The joined entity type.</typeparam>
	/// <param name="predicate">The filter expression to negate.</param>
	/// <returns>The same builder with the negated predicate applied.</returns>
	public DataQueryBuilder<TData> WhereNot<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
		=> AddPredicate(predicate, ExpressionType.AndAlso, negate: true);

	private DataQueryBuilder<TData> AddPredicate(
		LambdaExpression predicate,
		ExpressionType combineWith,
		bool negate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		LambdaExpression incoming = negate
			? Expression.Lambda(predicate.Type, Expression.Not(predicate.Body), predicate.Parameters)
			: predicate;

		_predicate = _predicate is null
			? incoming
			: CombinePredicates(_predicate, incoming, combineWith);

		return this;
	}

	/// <summary>
	/// Builds the lambda of two combined predicates over <paramref name="parameters"/>. Its delegate type is taken
	/// from <paramref name="template"/>, a typed lambda of the caller over the same parameter types; only when
	/// there is none is it built at run time, where dynamic code is supported.
	/// </summary>
	private static LambdaExpression MakeLambda(
		Expression body,
		List<ParameterExpression> parameters,
		LambdaExpression? template)
	{
		if (template is not null)
		{
			return Expression.Lambda(template.Type, body, parameters);
		}

		if (!RuntimeFeature.IsDynamicCodeSupported)
		{
			throw new NotSupportedException(
				"Predicates over different joined entities cannot be combined where dynamic code is not " +
				"supported (native AOT): their combination needs a delegate type built at run time. Write them as " +
				$"one lambda over every joined entity: Where<{string.Join(", ", parameters.Skip(1).Select(p => p.Type.Name))}>(...).");
		}

		return Expression.Lambda(body, parameters);
	}

	/// <summary>
	/// Adds an inner join to the query.
	/// </summary>
	public DataQueryBuilder<TData> InnerJoin<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Inner, onExpression, tableAlias);
		_joins.Add(join);
		return this;
	}

	/// <summary>
	/// Adds a left join to the query.
	/// </summary>
	public DataQueryBuilder<TData> LeftJoin<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Left, onExpression, tableAlias);
		_joins.Add(join);
		return this;
	}

	/// <summary>
	/// Adds a right join to the query.
	/// </summary>
	public DataQueryBuilder<TData> RightJoin<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Right, onExpression, tableAlias);
		_joins.Add(join);
		return this;
	}

	/// <summary>
	/// Adds a full outer join to the query.
	/// </summary>
	public DataQueryBuilder<TData> FullJoin<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TJoin>(
		Expression<Func<TData, TJoin, bool>> onExpression,
		string? tableAlias = null)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(onExpression);
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Full, onExpression, tableAlias);
		_joins.Add(join);
		return this;
	}

	/// <summary>
	/// Adds a cross join to the query.
	/// </summary>
	public DataQueryBuilder<TData> CrossJoin<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TJoin>(string? tableAlias = null)
		where TJoin : class
	{
		var join = new JoinClause<TData, TJoin>(SqlJoinType.Cross, null, tableAlias);
		_joins.Add(join);
		return this;
	}

	/// <summary>
	/// Adds ascending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	public DataQueryBuilder<TData> OrderBy<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: false);
		_orderBy.Add(order);
		return this;
	}

	/// <summary>
	/// Adds ascending ordering by the specified property from a joined entity.
	/// </summary>
	public DataQueryBuilder<TData> OrderBy<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: false);
		_orderBy.Add(order);
		return this;
	}

	/// <summary>
	/// Adds descending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	public DataQueryBuilder<TData> OrderByDescending<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: true);
		_orderBy.Add(order);
		return this;
	}

	/// <summary>
	/// Adds descending ordering by the specified property from a joined entity.
	/// </summary>
	public DataQueryBuilder<TData> OrderByDescending<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);

		var order = new OrderClause(keySelector, Descending: true);
		_orderBy.Add(order);
		return this;
	}

	/// <summary>
	/// Adds additional ascending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	public DataQueryBuilder<TData> ThenBy<TKey>(Expression<Func<TData, TKey>> keySelector)
		=> OrderBy(keySelector);

	/// <summary>
	/// Adds additional descending ordering by the specified property.
	/// </summary>
	/// <typeparam name="TKey">The type of the ordering key.</typeparam>
	/// <param name="keySelector">The expression selecting the property to order by.</param>
	/// <returns>A new builder with the ordering applied.</returns>
	public DataQueryBuilder<TData> ThenByDescending<TKey>(Expression<Func<TData, TKey>> keySelector)
		=> OrderByDescending(keySelector);

	/// <summary>
	/// Skips the specified number of data.
	/// </summary>
	/// <param name="count">The number of entities to skip.</param>
	/// <returns>A new builder with skip applied.</returns>
	public DataQueryBuilder<TData> Skip(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Skip.");
		}

		_skip = count;
		return this;
	}

	/// <summary>
	/// Takes the specified number of data.
	/// </summary>
	/// <param name="count">The maximum number of entities to return.</param>
	/// <returns>A new builder with take applied.</returns>
	public DataQueryBuilder<TData> Take(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Take.");
		}

		_take = count;
		return this;
	}

	/// <summary>
	/// Applies a maximum row count using the dialect-specific limit clause.
	/// </summary>
	/// <param name="count">The maximum number of entities to return.</param>
	/// <returns>A new builder with TOP applied.</returns>
	public DataQueryBuilder<TData> Top(int count)
	{
		ThrowIfNegativePagingValue(count);
		if (_skip.HasValue || _take.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Skip, Take, or Page.");
		}

		_top = count;
		return this;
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
	public DataQueryBuilder<TData> Page(int pageIndex, int pageSize)
	{
		if (_top.HasValue)
		{
			throw new InvalidOperationException("TOP cannot be combined with Page.");
		}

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
			_skip = DataQueryArgs.PagingProductMarker(indexSlot, sizeSlot);
			_take = pageSize;
			return this;
		}

		ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
		ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

		_skip = pageIndex * pageSize;
		_take = pageSize;
		return this;
	}

	/// <summary>
	/// Rejects a negative paging value, unless it is the marker an <see cref="int"/> argument slot
	/// of a compiled query evaluates to.
	/// </summary>
	private static void ThrowIfNegativePagingValue(int count)
	{
		if (count < 0 && !DataQueryArgs.IsPagingMarker(count))
		{
			throw new ArgumentOutOfRangeException(nameof(count), count, "The paging value must be non-negative.");
		}
	}

	/// <summary>
	/// Applies distinct to the result set.
	/// </summary>
	/// <returns>A new builder with distinct applied.</returns>
	public DataQueryBuilder<TData> Distinct()
	{
		_isDistinct = true;
		return this;
	}

	/// <summary>
	/// Adds a grouping expression to the query.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the grouping.</remarks>
	public DataQueryBuilder<TData> GroupBy<TKey>(Expression<Func<TData, TKey>> keySelector)
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		_groupBy.Add(keySelector);
		return this;
	}

	/// <summary>
	/// Adds a grouping expression to the query with a joined entity.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the grouping.</remarks>
	public DataQueryBuilder<TData> GroupBy<TJoin, TKey>(Expression<Func<TData, TJoin, TKey>> keySelector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(keySelector);
		_groupBy.Add(keySelector);
		return this;
	}

	/// <summary>
	/// Adds a HAVING predicate applied after grouping.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the HAVING clause.</remarks>
	public DataQueryBuilder<TData> Having(Expression<Func<TData, bool>> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);
		_having = predicate;
		return this;
	}

	/// <summary>
	/// Adds a HAVING predicate applied after grouping with a joined entity.
	/// </summary>
	/// <remarks>You may use the <see cref="SqlFunctions"/> class to apply aggregate functions in the HAVING clause.</remarks>
	public DataQueryBuilder<TData> Having<TJoin>(Expression<Func<TData, TJoin, bool>> predicate)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(predicate);
		_having = predicate;
		return this;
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
	}

	/// <summary>
	/// Projects the entities and a joined entity to the specified result type.
	/// </summary>
	public DataQuery<TData, TResult> Select<TJoin, TResult>(Expression<Func<TData, TJoin, TResult>> selector)
		where TJoin : class
	{
		ArgumentNullException.ThrowIfNull(selector);

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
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

		return new(
			_source,
			_predicate,
			selector,
			[.. _joins],
			[.. _groupBy],
			_having,
			[.. _orderBy],
			_skip,
			_take,
			_top,
			_isDistinct,
			SelectorTranslatabilityVisitor.Classify(selector));
	}

	// Cached per closed generic type
	private static readonly Expression<Func<TData, TData>> _identitySelector = static e => e;

	/// <summary>
	/// Builds the query returning the entity itself (identity projection).
	/// </summary>
	/// <returns>A completed query.</returns>
	public DataQuery<TData, TData> Build()
		=> Select(_identitySelector);

	/// <summary>
	/// Combines two predicates that may name different sets of joined entities.
	/// </summary>
	/// <remarks>
	/// The parameter lists are merged the same way the SQL builder resolves them: parameter 0 is always
	/// the base entity, and every later parameter is identified by its CLR type. Two predicates that both
	/// mention the same joined type therefore share one merged parameter, and the result is a single
	/// lambda the builder can bind to table aliases.
	/// </remarks>
	private static LambdaExpression CombinePredicates(
		LambdaExpression left,
		LambdaExpression right,
		ExpressionType combineWith)
	{
		// The lambda naming every joined entity of the other (if either does) is merged first, so that the merged
		// parameters are its parameters, in its order: the combination then takes its delegate type, and no
		// delegate type is built at run time.
		LambdaExpression? template = Covers(right, left) ? right : Covers(left, right) ? left : null;
		bool rightFirst = ReferenceEquals(template, right) && !ReferenceEquals(template, left);

		ParameterExpression baseParameter = Expression.Parameter(typeof(TData), "x");
		var merged = new List<ParameterExpression> { baseParameter };
		var byType = new Dictionary<Type, ParameterExpression>();

		Dictionary<ParameterExpression, ParameterExpression> MapParameters(LambdaExpression lambda)
		{
			var map = new Dictionary<ParameterExpression, ParameterExpression>();

			for (int i = 0; i < lambda.Parameters.Count; i++)
			{
				ParameterExpression parameter = lambda.Parameters[i];

				if (i == 0)
				{
					map[parameter] = baseParameter;
					continue;
				}

				if (!byType.TryGetValue(parameter.Type, out ParameterExpression? shared))
				{
					shared = Expression.Parameter(parameter.Type, $"j{merged.Count}");
					byType[parameter.Type] = shared;
					merged.Add(shared);
				}

				map[parameter] = shared;
			}

			return map;
		}

		Dictionary<ParameterExpression, ParameterExpression> rightMap;
		Dictionary<ParameterExpression, ParameterExpression> leftMap;
		if (rightFirst)
		{
			rightMap = MapParameters(right);
			leftMap = MapParameters(left);
		}
		else
		{
			leftMap = MapParameters(left);
			rightMap = MapParameters(right);
		}

		Expression leftBody = ReplaceParameters(left.Body, leftMap);
		Expression rightBody = ReplaceParameters(right.Body, rightMap);

		BinaryExpression combined = combineWith == ExpressionType.OrElse
			? Expression.OrElse(leftBody, rightBody)
			: Expression.AndAlso(leftBody, rightBody);

		// The template's parameter types are the merged ones only if it names each joined type once.
		if (template is not null && !SameTypes(template.Parameters, merged))
		{
			template = null;
		}

		return MakeLambda(combined, merged, template);

		static bool Covers(LambdaExpression wide, LambdaExpression narrow)
		{
			for (int i = 1; i < narrow.Parameters.Count; i++)
			{
				Type joined = narrow.Parameters[i].Type;
				bool found = false;
				for (int k = 1; k < wide.Parameters.Count && !found; k++)
				{
					found = wide.Parameters[k].Type == joined;
				}

				if (!found)
				{
					return false;
				}
			}

			return true;
		}

		static bool SameTypes(IReadOnlyList<ParameterExpression> left, List<ParameterExpression> right)
		{
			if (left.Count != right.Count)
			{
				return false;
			}

			for (int i = 0; i < left.Count; i++)
			{
				if (left[i].Type != right[i].Type)
				{
					return false;
				}
			}

			return true;
		}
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
		SelectorEvaluation = selectorEvaluation;
	}

	/// <summary>
	/// This query reading at most <paramref name="rows"/> rows: its <see cref="Top"/> or <see cref="Take"/> lowered to
	/// <paramref name="rows"/> when it asks for more, or a <see cref="Take"/> of <paramref name="rows"/> when it has
	/// neither.
	/// </summary>
	internal DataQuery<TData, TResult> LimitedTo(int rows)
	{
		if (Top is { } top)
		{
			return top <= rows ? this : With(take: Take, top: rows);
		}

		if (Take is { } take && take <= rows)
		{
			return this;
		}

		return With(take: rows, top: null);

		DataQuery<TData, TResult> With(int? take, int? top) => new(
			Source,
			Predicate,
			Selector,
			(ImmutableArray<IJoinClause>)Joins,
			(ImmutableArray<LambdaExpression>)GroupBy,
			Having,
			(ImmutableArray<OrderClause>)OrderBy,
			Skip,
			take,
			top,
			IsDistinct,
			SelectorEvaluation);
	}
}

/// <summary>
/// Represents a join clause for a SQL query.
/// </summary>
internal sealed record JoinClause<
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TLeft,
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TRight>(
	SqlJoinType JoinType,
	LambdaExpression? OnExpression,
	string? TableAlias) : IJoinClause
	where TLeft : class
	where TRight : class
{
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
	public Type LeftType => typeof(TLeft);
	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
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

		Type type = Nullable.GetUnderlyingType(param.Type) ?? param.Type;
		return !type.IsPrimitive
			   && !type.IsEnum
			   && type != typeof(string)
			   && type != typeof(Guid)
			   && type != typeof(DateTime)
			   && type != typeof(DateTimeOffset)
			   && type != typeof(DateOnly)
			   && type != typeof(TimeOnly)
			   && type != typeof(decimal);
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
