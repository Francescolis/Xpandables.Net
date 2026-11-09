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
using System.Linq.Expressions;

namespace System.Data;

/// <summary>
/// Provides static methods for creating data updaters that specify property updates using either computed or constant
/// values.
/// </summary>
/// <remarks>DataUpdater is typically used in scenarios where you need to construct update operations for
/// data in a type-safe manner, such as building update expressions for data access layers or ORMs. The methods
/// allow you to define which properties to update and how their new values are determined, supporting both constant
/// assignments and computed expressions. A null property or value expression throws an ArgumentNullException; a constant
/// value may be null.</remarks>
public abstract class DataUpdater
{
	/// <summary>
	/// Creates a new instance of the DataUpdater for the specified source type.
	/// </summary>
	/// <typeparam name="TData">The type of the source data that the updater will operate on. This type must be a reference type.</typeparam>
	/// <returns>An instance of <see cref="DataUpdater{TSource}"/> that can be used to update data of the specified type.</returns>
	public static DataUpdater<TData> For<TData>()
		where TData : class
		=> new();

	/// <summary>
	/// Creates a new updater with a property set to a computed value.
	/// <example>
	/// <code>
	/// DataUpdater&lt;User&gt; updater = DataUpdater
	///     .SetProperty&lt;User, int&gt;(u =&gt; u.LoginCount, u =&gt; u.LoginCount + 1)
	///     .SetProperty(u =&gt; u.Status, "Active");
	/// </code>
	/// </example>
	/// </summary>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TProperty">The type of the property being updated.</typeparam>
	/// <param name="propertyExpression">An expression that selects the property to update.</param>
	/// <param name="valueExpression">An expression that computes the new value for the property.</param>
	/// <returns>A new <see cref="DataUpdater{TSource}"/> instance with the specified property update.</returns>
	/// <exception cref="ArgumentNullException">Thrown when any parameter is null.</exception>
	public static DataUpdater<TData> SetProperty<TData, TProperty>(
		Expression<Func<TData, TProperty>> propertyExpression,
		Expression<Func<TData, TProperty>> valueExpression)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(propertyExpression);
		ArgumentNullException.ThrowIfNull(valueExpression);

		DataUpdater<TData> updater = new();
		return updater.SetProperty(propertyExpression, valueExpression);
	}

	/// <summary>
	/// Creates a new updater with a property set to a constant value.
	/// <example>
	/// <code>
	/// DataUpdater&lt;User&gt; updater = DataUpdater
	///     .SetProperty&lt;User, string&gt;(u =&gt; u.Status, "Active")
	///     .SetProperty(u =&gt; u.IsEnabled, true);
	/// </code>
	/// </example>
	/// </summary>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TProperty">The type of the property being updated.</typeparam>
	/// <param name="propertyExpression">An expression that selects the property to update.</param>
	/// <param name="value">The constant value to set for the property.</param>
	/// <returns>A new <see cref="DataUpdater{TSource}"/> instance with the specified property update.</returns>
	/// <exception cref="ArgumentNullException">Thrown when propertyExpression is null.</exception>
	public static DataUpdater<TData> SetProperty<TData, TProperty>(
		Expression<Func<TData, TProperty>> propertyExpression,
		TProperty value)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(propertyExpression);

		DataUpdater<TData> updater = new();
		return updater.SetProperty(propertyExpression, value);
	}

	/// <summary>
	/// Compiles an update with no runtime arguments. The <c>UPDATE</c> statement is produced once per
	/// <see cref="IDataSqlBuilder"/> and reused on every execution.
	/// </summary>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <param name="factory">Builds the filter and the property updates. It runs once, now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="factory"/>, the query or the updater it returns is
	/// <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">The updater has no property update, or the query reads from a custom
	/// <see cref="DataQuerySource"/>.</exception>
	/// <exception cref="NotSupportedException">The query is not a plain filter: it has a join, <c>Skip</c>, <c>Take</c>,
	/// <c>Top</c>, an ordering, a grouping, <c>Having</c> or <c>Distinct</c>.</exception>
	public static CompiledDataUpdate<TData> Compile<TData>(
		Func<(DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory();
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with one runtime argument. Inside <paramref name="factory"/>, reading a slot of
	/// <see cref="DataQueryArgs{T1}"/> — in the filter or in a computed value — emits a parameter placeholder instead of
	/// a value; the value is supplied by <c>Bind</c> on the returned update.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A slot read in a property value must be written as a computed value, <c>SetProperty(e =&gt; e.Status, e =&gt;
	/// args.Value)</c>: the constant overload, <c>SetProperty(e =&gt; e.Status, args.Value)</c>, reads the slot now and
	/// binds its placeholder value for ever (reported by the XDQ005 analyzer, as is a slot passed to a method the factory
	/// calls or kept in a local).
	/// </para>
	/// <para>
	/// Every other value — constants, captured locals, <c>DateTime.UtcNow</c> — is evaluated once, when the statement is
	/// first produced (a value that changes between calls, such as <c>DateTime.UtcNow</c>, is reported by XDQ006: pass
	/// it as an argument). A slot cannot supply a collection for an <c>IN</c> clause.
	/// </para>
	/// <example>
	/// <code>
	/// private static readonly CompiledDataUpdate&lt;Product, decimal&gt; Reprice =
	///     DataUpdater.Compile&lt;Product, decimal&gt;(args =&gt; (
	///         DataQuery.For&lt;Product&gt;().Where(p =&gt; p.IsActive).Build(),
	///         DataUpdater.For&lt;Product&gt;().SetProperty(p =&gt; p.Price, p =&gt; p.Price * args.Value)));
	///
	/// int changed = await repository.UpdateAsync(Reprice, 1.1m, cancellationToken);
	/// </code>
	/// </example>
	/// </remarks>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg">The argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg> Compile<TData, TArg>(
		Func<DataQueryArgs<TArg>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg>());
		return new(query, updater, static arg => [arg], arity: 1);
	}

	/// <summary>
	/// Compiles an update whose arguments are the properties of <typeparamref name="TArgs"/>, a <c>[DataQueryArgs]</c>
	/// type of your own. Inside <paramref name="factory"/>, reading a property emits a parameter placeholder; at
	/// execution time <c>Bind(args)</c> reads the same properties off the instance you pass.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArgs">The argument type; its public instance properties are the slots.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	/// <exception cref="InvalidOperationException"><typeparamref name="TArgs"/> is not registered — it is neither a
	/// <c>[DataQueryArgs]</c> type compiled with the <c>Xpandables.Generators</c> package nor registered by hand — or its
	/// <see cref="IDataQueryArgs.ReadSlots"/> disagrees with the registered slot order.</exception>
	public static CompiledDataUpdate<TData, TArgs> Compile<TData, TArgs>(
		Func<TArgs, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
		where TArgs : IDataQueryArgs
	{
		ArgumentNullException.ThrowIfNull(factory);
		TArgs placeholder = DataQueryArgs.CreatePlaceholder<TArgs>();
		DataQueryArgs.ValidateReader(placeholder, typeof(TArgs));
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(placeholder);
		return new(query, updater, static args => args.ReadSlots(), DataQueryArgs.GetSlotNames(typeof(TArgs)).Count);
	}

	/// <summary>
	/// Compiles an update with 2 runtime arguments, read from the slots of <see cref="DataQueryArgs{T1, T2}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2> Compile<TData, TArg1, TArg2>(
		Func<DataQueryArgs<TArg1, TArg2>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 3 runtime arguments, read from the slots of <see cref="DataQueryArgs{T1, T2, T3}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3> Compile<TData, TArg1, TArg2, TArg3>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 4 runtime arguments, read from the slots of <see cref="DataQueryArgs{T1, T2, T3, T4}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4> Compile<TData, TArg1, TArg2, TArg3, TArg4>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 5 runtime arguments, read from the slots of
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 6 runtime arguments, read from the slots of
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 7 runtime arguments, read from the slots of
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <typeparam name="TArg7">The seventh argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7>());
		return new(query, updater);
	}

	/// <summary>
	/// Compiles an update with 8 runtime arguments, read from the slots of
	/// <see cref="DataQueryArgs{T1, T2, T3, T4, T5, T6, T7, T8}"/>.
	/// </summary>
	/// <inheritdoc cref="Compile{TData, TArg}(Func{DataQueryArgs{TArg}, ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/remarks"/>
	/// <typeparam name="TData">The type of the data being updated.</typeparam>
	/// <typeparam name="TArg1">The first argument type.</typeparam>
	/// <typeparam name="TArg2">The second argument type.</typeparam>
	/// <typeparam name="TArg3">The third argument type.</typeparam>
	/// <typeparam name="TArg4">The fourth argument type.</typeparam>
	/// <typeparam name="TArg5">The fifth argument type.</typeparam>
	/// <typeparam name="TArg6">The sixth argument type.</typeparam>
	/// <typeparam name="TArg7">The seventh argument type.</typeparam>
	/// <typeparam name="TArg8">The eighth argument type.</typeparam>
	/// <param name="factory">Builds the filter and the property updates from the argument placeholders. It runs once,
	/// now.</param>
	/// <returns>The compiled update; keep it in a static field and bind it at execution time.</returns>
	/// <inheritdoc cref="Compile{TData}(Func{ValueTuple{DataQuery{TData, TData}, DataUpdater{TData}}})" path="/exception"/>
	public static CompiledDataUpdate<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8> Compile<TData, TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8>(
		Func<DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8>, (DataQuery<TData, TData> Query, DataUpdater<TData> Updater)> factory)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(factory);
		(DataQuery<TData, TData> query, DataUpdater<TData> updater) = factory(new DataQueryArgs<TArg1, TArg2, TArg3, TArg4, TArg5, TArg6, TArg7, TArg8>());
		return new(query, updater);
	}
}

/// <summary>
/// Provides a fluent API for building update operations on data.
/// <example>
/// <code>
/// DataUpdater&lt;Product&gt; updater = DataUpdater
///     .For&lt;Product&gt;()
///     .SetProperty(e=&gt; e.Price, e =&gt; e.Price * 1.1m) // Increase price by 10%
///     .SetProperty(e=&gt; e.LastUpdated, DateTime.UtcNow); // Set last updated to now
/// </code>
/// </example>
/// </summary>
/// <typeparam name="TData">The type of the entity being updated.</typeparam>
/// <remarks>This class allows for the construction of multiple property updates in a fluent manner,
/// which can then be used with bulk update operations. It maintains a collection of property-value
/// expressions that can be applied to database update operations.</remarks>
public sealed class DataUpdater<TData> : DataUpdater
	where TData : class
{
	private readonly List<IDataPropertyUpdate<TData>> _updates;
	private readonly IReadOnlyList<IDataPropertyUpdate<TData>> _readOnlyUpdates;
	private readonly bool _isFrozen;

	/// <summary>
	/// Initializes a new instance of the <see cref="DataUpdater{TSource}"/> class.
	/// </summary>
	public DataUpdater()
	{
		_updates = [];
		_readOnlyUpdates = _updates.AsReadOnly();
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="DataUpdater{TSource}"/> class with an initial property update.
	/// </summary>
	/// <param name="update">The initial property update expression.</param>
	public DataUpdater(IDataPropertyUpdate<TData> update)
	{
		ArgumentNullException.ThrowIfNull(update);
		_updates = [update];
		_readOnlyUpdates = _updates.AsReadOnly();
	}

	// A frozen copy: a compiled update owns it, so the statement it caches cannot go stale.
	private DataUpdater(List<IDataPropertyUpdate<TData>> updates)
	{
		_updates = updates;
		_readOnlyUpdates = _updates.AsReadOnly();
		_isFrozen = true;
	}

	/// <summary>
	/// Gets the collection of property update expressions.
	/// </summary>
	/// <remarks>This property is used internally by repository implementations to access the
	/// accumulated property updates for bulk operations.</remarks>
	public IReadOnlyList<IDataPropertyUpdate<TData>> Updates => _readOnlyUpdates;

	/// <summary>
	/// Gets a value indicating whether the updater is read-only: the updater of a <see cref="CompiledDataUpdateBase{TData}"/>
	/// cannot change, since the statement produced from it is reused.
	/// </summary>
	public bool IsFrozen => _isFrozen;

	/// <summary>
	/// Returns a read-only copy of this updater, or this updater when it is already read-only.
	/// </summary>
	internal DataUpdater<TData> Freeze() => _isFrozen ? this : new(new List<IDataPropertyUpdate<TData>>(_updates));

	/// <summary>
	/// Adds another property update with a computed value to the current updater.
	/// </summary>
	/// <exception cref="InvalidOperationException">The updater is frozen (<see cref="IsFrozen"/>).</exception>
	public DataUpdater<TData> SetProperty<TProperty>(
		Expression<Func<TData, TProperty>> propertyExpression,
		Expression<Func<TData, TProperty>> valueExpression)
	{
		ArgumentNullException.ThrowIfNull(propertyExpression);
		ArgumentNullException.ThrowIfNull(valueExpression);
		ThrowIfFrozen();

		var update = new ComputedPropertyUpdate<TData, TProperty>(propertyExpression, valueExpression);
		_updates.Add(update);

		return this;
	}

	/// <summary>
	/// Adds another property update with a constant value to the current updater.
	/// </summary>
	/// <exception cref="InvalidOperationException">The updater is frozen (<see cref="IsFrozen"/>).</exception>
	public DataUpdater<TData> SetProperty<TProperty>(
		Expression<Func<TData, TProperty>> propertyExpression,
		TProperty value)
	{
		ArgumentNullException.ThrowIfNull(propertyExpression);
		ThrowIfFrozen();

		var update = new ConstantPropertyUpdate<TData, TProperty>(propertyExpression, value);
		_updates.Add(update);

		return this;
	}

	private void ThrowIfFrozen()
	{
		if (_isFrozen)
		{
			throw new InvalidOperationException(
				"The updater belongs to a compiled update and cannot change. Create a new updater with DataUpdater.For<TData>().");
		}
	}
}
