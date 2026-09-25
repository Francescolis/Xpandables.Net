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
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// A query whose SQL has already been produced for a given <see cref="IDataSqlBuilder"/> and
/// whose parameter values have been bound. A repository executes it without translating the
/// expression tree again.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
/// <remarks>
/// Obtained from <see cref="CompiledDataQuery{TData, TResult}.Bind()"/> and its typed
/// counterparts. The members inherited from <see cref="IDataQuery{TData, TResult}"/> expose the
/// template the query was compiled from, which the mapper still needs to materialise rows.
/// </remarks>
public interface IBoundDataQuery<TData, TResult> : IDataQuery<TData, TResult>
	where TData : class
{
	/// <summary>
	/// Returns the SELECT statement with the bound argument values.
	/// </summary>
	SqlQueryResult BuildSelect(IDataSqlBuilder builder);

	/// <summary>
	/// Returns the COUNT statement with the bound argument values.
	/// </summary>
	SqlQueryResult BuildCount(IDataSqlBuilder builder);

	/// <summary>
	/// Returns the DELETE statement with the bound argument values.
	/// </summary>
	SqlQueryResult BuildDelete(IDataSqlBuilder builder);

	/// <summary>
	/// Returns the UPDATE statement with the bound argument values.
	/// </summary>
	SqlQueryResult BuildUpdate(IDataSqlBuilder builder, DataUpdater<TData> updater);
}

/// <summary>
/// Base of the compiled queries: holds the query template and the SQL produced from it, one
/// set per <see cref="IDataSqlBuilder"/> the query is executed against.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
/// <remarks>
/// <para>
/// The SQL is produced the first time the query meets a builder — the SELECT and the COUNT together, from one
/// translation — then reused for the lifetime of that builder. A builder is normally a singleton, so in practice
/// the translation runs once per process and per dialect. An UPDATE whose updater sets only constant values is
/// translated once per set of updated properties; the values are bound per execution.
/// </para>
/// <para>
/// Everything in the template that is not an argument slot is fixed at compile time: a captured
/// local, <c>DateTime.UtcNow</c>, paging values. Only values read from the
/// <see cref="DataQueryArgs{T1}"/> slots vary between executions.
/// </para>
/// </remarks>
public abstract class CompiledDataQueryBase<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>
	where TData : class
{
	private readonly ConditionalWeakTable<IDataSqlBuilder, Plan> _plans = [];
	private readonly ConditionalWeakTable<IDataSqlBuilder, Plan>.CreateValueCallback _createPlan;
	private readonly int _arity;

	private protected CompiledDataQueryBase(IDataQuery<TData, TResult> template, int arity)
	{
		ArgumentNullException.ThrowIfNull(template);
		Template = template;
		_arity = arity;

		// Created once: a lambda passed at each lookup would allocate a closure per execution.
		_createPlan = builder => new Plan(builder, Template, _arity);
	}

	/// <summary>
	/// Gets the query the SQL is produced from. Its argument slots hold placeholder values.
	/// </summary>
	public IDataQuery<TData, TResult> Template { get; }

	/// <summary>
	/// Produces the SELECT and COUNT statements for <paramref name="builder"/> now rather than
	/// on first execution, so that an unsupported construct surfaces at start-up.
	/// </summary>
	/// <param name="builder">The SQL builder to prepare the statements for.</param>
	public void Prepare(IDataSqlBuilder builder)
	{
		ArgumentNullException.ThrowIfNull(builder);
		Plan plan = GetPlan(builder);
		_ = plan.Select;
		_ = plan.Count;
	}

	private protected BoundDataQuery<TData, TResult> BindCore(object?[] arguments) => new(this, arguments);

	private Plan GetPlan(IDataSqlBuilder builder) =>
		_plans.TryGetValue(builder, out Plan? plan) ? plan : _plans.GetValue(builder, _createPlan);

	internal SqlQueryResult BindSelect(IDataSqlBuilder builder, object?[] arguments) =>
		Bind(GetPlan(builder).Select, arguments);

	internal SqlQueryResult BindCount(IDataSqlBuilder builder, object?[] arguments) =>
		Bind(GetPlan(builder).Count, arguments);

	internal SqlQueryResult BindDelete(IDataSqlBuilder builder, object?[] arguments) =>
		Bind(GetPlan(builder).Delete, arguments);

	internal SqlQueryResult BindUpdate(IDataSqlBuilder builder, DataUpdater<TData> updater, object?[] arguments)
	{
		ArgumentNullException.ThrowIfNull(builder);
		ArgumentNullException.ThrowIfNull(updater);
		if (Template is not IDataQuery<TData, TData> identity)
		{
			throw new InvalidOperationException("Only a query projecting the entity itself can drive an UPDATE.");
		}

		// An updater of constant values has one parameter per update, first, in order: the statement of its set of
		// properties is translated once, and only those parameters are made from this updater's values. A computed
		// value is an expression of its own, translated with the statement every time.
		if (builder is DataSqlBuilderBase updates && UpdateShape.Of(updater) is { } shape)
		{
			SqlQueryResult template = GetPlan(builder).GetUpdate(shape, () => builder.BuildUpdate(identity, updater));
			SqlParameter[] parameters = [.. template.Parameters];
			for (int i = 0; i < updater.Updates.Count; i++)
			{
				parameters[i] = updates.CreateUpdateParameter(updater.Updates[i], parameters[i].Name);
			}

			return Bind(new SqlQueryResult(template.Sql, parameters), arguments);
		}

		return Bind(Plan.CheckArity(builder.BuildUpdate(identity, updater), _arity), arguments);
	}

	/// <summary>The properties an updater of constant values sets, in order: the key of its cached statement.</summary>
	private sealed class UpdateShape : IEquatable<UpdateShape>
	{
		private readonly MemberInfo[] _members;
		private readonly int _hash;

		private UpdateShape(MemberInfo[] members)
		{
			_members = members;
			var hash = new HashCode();
			foreach (MemberInfo member in members)
			{
				hash.Add(member);
			}

			_hash = hash.ToHashCode();
		}

		public static UpdateShape? Of(DataUpdater<TData> updater)
		{
			var members = new MemberInfo[updater.Updates.Count];
			for (int i = 0; i < members.Length; i++)
			{
				IDataPropertyUpdate<TData> update = updater.Updates[i];
				if (!update.IsConstant || update.PropertyExpression.Body is not MemberExpression { Member: var member })
				{
					return null;
				}

				members[i] = member;
			}

			return new UpdateShape(members);
		}

		public bool Equals(UpdateShape? other) =>
			other is not null && other._hash == _hash && other._members.AsSpan().SequenceEqual(_members);

		public override bool Equals(object? obj) => Equals(obj as UpdateShape);

		public override int GetHashCode() => _hash;
	}

	/// <summary>
	/// Replaces every argument placeholder in <paramref name="template"/> by the corresponding
	/// value, applying the parameter's format when it has one.
	/// </summary>
	internal static SqlQueryResult Bind(SqlQueryResult template, object?[] arguments)
	{
		IReadOnlyList<SqlParameter> source = template.Parameters;
		if (source.Count == 0)
		{
			return template;
		}

		var bound = new SqlParameter[source.Count];
		for (int i = 0; i < bound.Length; i++)
		{
			SqlParameter parameter = source[i];
			if (!parameter.IsArgument)
			{
				bound[i] = parameter;
				continue;
			}

			object? value = parameter.ArgumentTransform is null
				? arguments[parameter.ArgumentIndex]
				: parameter.ArgumentTransform(arguments);

			bound[i] = parameter.Kind is SqlParameterKind.Array
				// A set bound as one array parameter (PostgreSQL): its elements, whatever the argument's collection.
				? parameter with
				{
					Values = value is System.Collections.IEnumerable elements and not string ? [.. elements.Cast<object?>()] : [],
					ArgumentIndex = -1,
					ArgumentTransform = null
				}
				: parameter with
				{
					Value = value,
					ArgumentIndex = -1,
					ArgumentTransform = null
				};
		}

		return new SqlQueryResult(template.Sql, bound);
	}

	/// <summary>
	/// The statements produced for one builder, each built on first use and shared by every thread
	/// that executes the query afterwards.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A statement is published as a reference to an immutable <see cref="Statement"/>, never as a
	/// <see cref="SqlQueryResult"/> value: that struct holds two references, and writing a
	/// <c>Nullable&lt;SqlQueryResult&gt;</c> field is not atomic, so a concurrent reader could see
	/// <c>HasValue</c> before the SQL and parameters and execute an empty or null statement.
	/// </para>
	/// <para>
	/// Two threads on a cold plan may both build the statement; the first to publish wins and both
	/// use its instance. The parameter list is frozen so that no caller — a command interceptor,
	/// for instance — can alter what every later execution reuses.
	/// </para>
	/// </remarks>
	private sealed class Plan
	{
		private readonly IDataSqlBuilder _builder;
		private readonly IDataQuery<TData, TResult> _template;
		private readonly int _arity;
		private readonly Statement _select;
		private readonly Statement _count;
		private readonly BoundedCache<UpdateShape, Statement> _updates = new(capacity: 64);
		private Statement? _delete;

		// The SELECT and the COUNT are built together, from one translation, when the plan is created: there is no
		// statement left to build on a later execution.
		public Plan(IDataSqlBuilder builder, IDataQuery<TData, TResult> template, int arity)
		{
			_builder = builder;
			_template = template;
			_arity = arity;

			SqlPagedQueryResult statements = builder.BuildSelectAndCount(template);
			_select = Freeze(statements.Select, arity);
			_count = Freeze(statements.Count, arity);
		}

		public SqlQueryResult Select => _select.Result;

		public SqlQueryResult Count => _count.Result;

		public SqlQueryResult GetUpdate(UpdateShape shape, Func<SqlQueryResult> build) =>
			_updates.GetOrAdd(shape, _ => Freeze(build(), _arity)).Result;

		public SqlQueryResult Delete =>
			(Volatile.Read(ref _delete) ?? Publish(ref _delete, _template is IDataQuery<TData, TData> identity
				? _builder.BuildDelete(identity)
				: throw new InvalidOperationException("Only a query projecting the entity itself can drive a DELETE."))).Result;

		private Statement Publish(ref Statement? field, SqlQueryResult built)
		{
			Statement statement = Freeze(built, _arity);
			return Interlocked.CompareExchange(ref field, statement, null) ?? statement;
		}

		private static Statement Freeze(SqlQueryResult built, int arity)
		{
			SqlQueryResult checkedResult = CheckArity(built, arity);
			return new Statement(new SqlQueryResult(checkedResult.Sql, Freeze(checkedResult.Parameters)));
		}

		private static ReadOnlyCollection<SqlParameter> Freeze(IReadOnlyList<SqlParameter> parameters)
		{
			if (parameters.Count == 0)
			{
				return ReadOnlyCollection<SqlParameter>.Empty;
			}

			SqlParameter[] copy = [.. parameters];
			return Array.AsReadOnly(copy);
		}

		private sealed class Statement(SqlQueryResult result)
		{
			public SqlQueryResult Result { get; } = result;
		}

		public static SqlQueryResult CheckArity(SqlQueryResult result, int arity)
		{
			foreach (SqlParameter parameter in result.Parameters)
			{
				if (parameter.ArgumentIndex >= arity)
				{
					throw new InvalidOperationException(
						$"The query reads argument slot {parameter.ArgumentIndex} but was compiled with {arity} argument(s).");
				}
			}

			return result;
		}
	}
}

/// <summary>
/// A compiled query with no runtime arguments: the SQL is produced once per builder and the
/// expression tree is never translated again.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 0) { }

	/// <summary>
	/// Returns the executable form of the query.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind() => BindCore([]);
}

/// <summary>
/// A compiled query with one runtime argument.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg">The argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
/// <example>
/// <code>
/// private static readonly CompiledDataQuery&lt;Product, decimal, ProductDto&gt; AbovePrice =
///     DataQuery.Compile&lt;Product, decimal, ProductDto&gt;(args =&gt;
///         DataQuery.For&lt;Product&gt;()
///             .Where(p =&gt; p.IsActive &amp;&amp; p.Price &gt; args.Value)
///             .OrderBy(p =&gt; p.Name)
///             .Select(p =&gt; new ProductDto(p.Id, p.Name)));
///
/// await foreach (ProductDto dto in repository.QueryAsync(AbovePrice, 100m, cancellationToken))
/// {
///     // ...
/// }
/// </code>
/// </example>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	private readonly Func<TArg, object?[]> _toArguments;

	internal CompiledDataQuery(IDataQuery<TData, TResult> template, Func<TArg, object?[]> toArguments, int arity)
		: base(template, arity) => _toArguments = toArguments;

	/// <summary>
	/// Returns the executable form of the query with the argument bound: to the
	/// <see cref="DataQueryArgs{T1}"/> slot when the query was compiled with a generic holder, or
	/// property by property when <typeparamref name="TArg"/> is a custom <see cref="IDataQueryArgs"/>.
	/// </summary>
	/// <remarks>
	/// A <see langword="null"/> argument is sent as <c>NULL</c>; a comparison against it follows the
	/// database's rules, so <c>column = NULL</c> matches nothing. Use a separate query for the
	/// <c>IS NULL</c> case.
	/// </remarks>
	public IBoundDataQuery<TData, TResult> Bind(TArg arg) => BindCore(_toArguments(arg));
}

/// <summary>
/// A compiled query with 2 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 2) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2) => BindCore([arg1, arg2]);
}

/// <summary>
/// A compiled query with 3 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 3) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3) => BindCore([arg1, arg2, arg3]);
}

/// <summary>
/// A compiled query with 4 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 4) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4) => BindCore([arg1, arg2, arg3, arg4]);
}

/// <summary>
/// A compiled query with 5 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 5) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5) => BindCore([arg1, arg2, arg3, arg4, arg5]);
}

/// <summary>
/// A compiled query with 6 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TArg6">The sixth argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 6) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6]);
}

/// <summary>
/// A compiled query with 7 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of data to query.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TArg6">The sixth argument type.</typeparam>
/// <typeparam name="TArg7">The seventh argument type.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 7) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6, TArg7 arg7) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6, arg7]);
}

/// <summary>
/// A compiled query with 8 runtime arguments.
/// </summary>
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
public sealed class CompiledDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8, TResult> : CompiledDataQueryBase<TData, TResult>
	where TData : class
{
	internal CompiledDataQuery(IDataQuery<TData, TResult> template) : base(template, arity: 8) { }

	/// <summary>
	/// Returns the executable form of the query with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7, T8}"/> slots, in order.
	/// </summary>
	public IBoundDataQuery<TData, TResult> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6, TArg7 arg7, TArg8 arg8) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8]);
}

/// <summary>
/// A compiled query paired with its argument values. Exposes the template through
/// <see cref="IDataQuery{TData, TResult}"/> so the mapper can materialise rows — with the paging
/// markers resolved, so a paged read sees the real page — and the bound statements through
/// <see cref="IBoundDataQuery{TData, TResult}"/> so the repository skips translation.
/// </summary>
internal sealed class BoundDataQuery<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TData, TResult>(CompiledDataQueryBase<TData, TResult> compiled, object?[] arguments)
	: IBoundDataQuery<TData, TResult>
	where TData : class
{
	private IDataQuery<TData, TResult> Template => compiled.Template;

	public SqlQueryResult BuildSelect(IDataSqlBuilder builder) => compiled.BindSelect(builder, arguments);

	public SqlQueryResult BuildCount(IDataSqlBuilder builder) => compiled.BindCount(builder, arguments);

	public SqlQueryResult BuildDelete(IDataSqlBuilder builder) => compiled.BindDelete(builder, arguments);

	public SqlQueryResult BuildUpdate(IDataSqlBuilder builder, DataUpdater<TData> updater) =>
		compiled.BindUpdate(builder, updater, arguments);

	public LambdaExpression? Predicate => Template.Predicate;
	public LambdaExpression Selector => Template.Selector;
	public IReadOnlyList<IJoinClause> Joins => Template.Joins;
	public IReadOnlyList<LambdaExpression> GroupBy => Template.GroupBy;
	public LambdaExpression? Having => Template.Having;
	public IReadOnlyList<OrderClause> OrderBy => Template.OrderBy;
	public int? Skip => DataQueryArgs.ResolvePaging(Template.Skip, arguments);
	public int? Take => DataQueryArgs.ResolvePaging(Template.Take, arguments);
	public int? Top => DataQueryArgs.ResolvePaging(Template.Top, arguments);
	public bool IsDistinct => Template.IsDistinct;
	public DataQuerySource? Source => Template.Source;
	public SelectorEvaluation SelectorEvaluation => Template.SelectorEvaluation;
}
