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
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Base of the compiled updates: holds the filter, the property updates and the <c>UPDATE</c> statement produced from
/// them, one per <see cref="IDataSqlBuilder"/> the update is executed against.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <remarks>
/// <para>
/// The statement is produced lazily the first time the update meets a builder, then reused for the lifetime of that
/// builder. A builder is normally a singleton, so in practice the translation runs once per process and per dialect.
/// </para>
/// <para>
/// Everything that is not an argument slot is fixed at compile time: constant property values, captured locals,
/// <c>DateTime.UtcNow</c>. Only values read from the <see cref="DataQueryArgs{T1}"/> slots vary between executions.
/// </para>
/// </remarks>
public abstract class CompiledDataUpdateBase<TData>
	where TData : class
{
	private readonly ConditionalWeakTable<IDataSqlBuilder, StrongBox<SqlQueryResult>> _statements = [];
	private readonly Filter _filter;
	private readonly int _arity;

	private protected CompiledDataUpdateBase(DataQuery<TData, TData> query, DataUpdater<TData> updater, int arity)
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(updater);

		// The checks the builder makes on every update are made once, here, so that a bad update surfaces at start-up; the
		// argument slots are checked when the statement is produced (Prepare, or the first execution).
		if (query.Source is not null)
		{
			throw new InvalidOperationException("UPDATE operations are not supported when a custom source is specified. Use the default table name instead.");
		}

		if (updater.Updates.Count == 0)
		{
			throw new InvalidOperationException("The updater must contain at least one property update.");
		}

		DataSqlBuilder.ThrowIfNotAFilter(query, "UPDATE");

		Updater = updater.Freeze();
		_filter = new Filter(query, arity);
		_arity = arity;
	}

	/// <summary>
	/// Gets the filter the statement is produced from. Its argument slots hold placeholder values.
	/// </summary>
	public IDataQuery<TData, TData> Template => _filter.Template;

	/// <summary>
	/// Gets the property updates the statement is produced from. The updater is frozen.
	/// </summary>
	public DataUpdater<TData> Updater { get; }

	/// <summary>
	/// Produces the UPDATE statement for <paramref name="builder"/> now rather than on first execution, so that an
	/// unsupported construct surfaces at start-up.
	/// </summary>
	/// <param name="builder">The SQL builder to prepare the statement for.</param>
	public void Prepare(IDataSqlBuilder builder)
	{
		ArgumentNullException.ThrowIfNull(builder);
		_ = GetStatement(builder);
	}

	private protected BoundDataUpdate<TData> BindCore(object?[] arguments) => new(this, arguments);

	internal IDataQuery<TData, TData> BindQuery(object?[] arguments) => _filter.BindQuery(arguments);

	internal SqlQueryResult BindUpdate(IDataSqlBuilder builder, object?[] arguments)
	{
		ArgumentNullException.ThrowIfNull(builder);
		return CompiledDataQueryBase<TData, TData>.Bind(GetStatement(builder), arguments);
	}

	// The statement of a builder already met is read without allocating; a race on a cold builder builds the statement
	// twice and keeps the first.
	private SqlQueryResult GetStatement(IDataSqlBuilder builder) =>
		(_statements.TryGetValue(builder, out StrongBox<SqlQueryResult>? statement)
			? statement
			: _statements.GetValue(builder, b => new StrongBox<SqlQueryResult>(
				CompiledDataQueryBase<TData, TData>.CheckArity(b.BuildUpdate(Template, Updater), _arity)))).Value;

	/// <summary>The filter as a compiled query, so that it binds like one.</summary>
	private sealed class Filter(IDataQuery<TData, TData> template, int arity) : CompiledDataQueryBase<TData, TData>(template, arity)
	{
		public BoundDataQuery<TData, TData> BindQuery(object?[] arguments) => BindCore(arguments);
	}
}

/// <summary>
/// A compiled update with no runtime arguments: the UPDATE statement is produced once per builder and the expression
/// trees are never translated again.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
public sealed class CompiledDataUpdate<TData> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 0) { }

	/// <summary>
	/// Returns the executable form of the update.
	/// </summary>
	public BoundDataUpdate<TData> Bind() => BindCore([]);
}

/// <summary>
/// A compiled update with one runtime argument.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg">The argument type.</typeparam>
/// <example>
/// <code>
/// private static readonly CompiledDataUpdate&lt;Product, int&gt; Deactivate =
///     DataUpdater.Compile&lt;Product, int&gt;(args =&gt; (
///         DataQuery.For&lt;Product&gt;().Where(p =&gt; p.CategoryId == args.Value).Build(),
///         DataUpdater.For&lt;Product&gt;().SetProperty(p =&gt; p.IsActive, false)));
///
/// int changed = await repository.UpdateAsync(Deactivate, categoryId, cancellationToken);
/// </code>
/// </example>
public sealed class CompiledDataUpdate<TData, TArg> : CompiledDataUpdateBase<TData>
	where TData : class
{
	private readonly Func<TArg, object?[]> _toArguments;

	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater, Func<TArg, object?[]> toArguments, int arity)
		: base(query, updater, arity) => _toArguments = toArguments;

	/// <summary>
	/// Returns the executable form of the update with the argument bound: to the <see cref="DataQueryArgs{T1}"/> slot
	/// when the update was compiled with a generic holder, or property by property when <typeparamref name="TArg"/> is a
	/// custom <see cref="IDataQueryArgs"/>.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg arg) => BindCore(_toArguments(arg));
}

/// <summary>
/// A compiled update with 2 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 2) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2) => BindCore([arg1, arg2]);
}

/// <summary>
/// A compiled update with 3 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 3) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3) => BindCore([arg1, arg2, arg3]);
}

/// <summary>
/// A compiled update with 4 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 4) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4) => BindCore([arg1, arg2, arg3, arg4]);
}

/// <summary>
/// A compiled update with 5 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 5) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5) => BindCore([arg1, arg2, arg3, arg4, arg5]);
}

/// <summary>
/// A compiled update with 6 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TArg6">The sixth argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 6) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6]);
}

/// <summary>
/// A compiled update with 7 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TArg6">The sixth argument type.</typeparam>
/// <typeparam name="TArg7">The seventh argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 7) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6, TArg7 arg7) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6, arg7]);
}

/// <summary>
/// A compiled update with 8 runtime arguments.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <typeparam name="TArg1">The first argument type.</typeparam>
/// <typeparam name="TArg2">The second argument type.</typeparam>
/// <typeparam name="TArg3">The third argument type.</typeparam>
/// <typeparam name="TArg4">The fourth argument type.</typeparam>
/// <typeparam name="TArg5">The fifth argument type.</typeparam>
/// <typeparam name="TArg6">The sixth argument type.</typeparam>
/// <typeparam name="TArg7">The seventh argument type.</typeparam>
/// <typeparam name="TArg8">The eighth argument type.</typeparam>
public sealed class CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8> : CompiledDataUpdateBase<TData>
	where TData : class
{
	internal CompiledDataUpdate(DataQuery<TData, TData> query, DataUpdater<TData> updater) : base(query, updater, arity: 8) { }

	/// <summary>
	/// Returns the executable form of the update with the arguments bound to the
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7, T8}"/> slots, in order.
	/// </summary>
	public BoundDataUpdate<TData> Bind(TArg1 arg1, TArg2 arg2, TArg3 arg3, TArg4 arg4, TArg5 arg5, TArg6 arg6, TArg7 arg7, TArg8 arg8) => BindCore([arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8]);
}

/// <summary>
/// A compiled update with its argument values bound: what
/// <see cref="IDataRepository{TData}.UpdateAsync(BoundDataUpdate{TData}, CancellationToken)"/> executes.
/// </summary>
/// <typeparam name="TData">The type of the data being updated.</typeparam>
/// <remarks>Obtained from <see cref="CompiledDataUpdate{TData}.Bind()"/> and its typed counterparts only: the update it
/// carries was checked when it was compiled, so a repository runs its statement without checking it again.</remarks>
public sealed class BoundDataUpdate<TData>
	where TData : class
{
	private readonly CompiledDataUpdateBase<TData> _compiled;
	private readonly object?[] _arguments;
	private IDataQuery<TData, TData>? _query;

	internal BoundDataUpdate(CompiledDataUpdateBase<TData> compiled, object?[] arguments)
	{
		_compiled = compiled;
		_arguments = arguments;
	}

	/// <summary>
	/// Gets the filter of the update with the bound argument values: the rows the statement changes. A repository that
	/// does not run the cached statement hands it, with <see cref="Updater"/>, to
	/// <see cref="IDataRepository{TData}.UpdateAsync(IDataQuery{TData, TData}, DataUpdater{TData}, CancellationToken)"/>.
	/// </summary>
	public IDataQuery<TData, TData> Query =>
		Volatile.Read(ref _query) ?? Interlocked.CompareExchange(ref _query, _compiled.BindQuery(_arguments), null) ?? _query!;

	/// <summary>
	/// Gets the property updates the update was compiled with. The updater is frozen.
	/// </summary>
	public DataUpdater<TData> Updater => _compiled.Updater;

	/// <summary>
	/// Returns the UPDATE statement with the bound argument values: the statement produced when the update first met
	/// <paramref name="builder"/>.
	/// </summary>
	/// <param name="builder">The SQL builder of the database the update runs against.</param>
	/// <returns>The SQL and its parameters.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
	public SqlQueryResult BuildUpdate(IDataSqlBuilder builder) => _compiled.BindUpdate(builder, _arguments);
}
