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
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// Provides functionality to map data from a database record to a specified result type.
/// </summary>
/// <remarks>
/// <para>Implements the <see cref="IDataSqlMapper"/> interface to enable custom mapping of database records to
/// objects. Use this class to convert data retrieved from a <see cref="DbDataReader"/> into strongly typed results
/// for application use.</para>
/// <para>Every decision that depends only on the result type and the shape of the result set — which constructor to
/// call, which column feeds which parameter, which properties are writable and at which ordinals they sit, and the
/// compiled setter for each — is resolved once per reader and held in a plan attached to that reader. A row then
/// costs a read, a conversion and a delegate call per bound column, with no dictionary of column names, no
/// <see cref="MethodBase.GetParameters"/> call and no attribute lookup. The plans are held in a
/// <see cref="ConditionalWeakTable{TKey, TValue}"/>, so they are collected with the reader they describe.</para>
/// </remarks>
public sealed class DataSqlMapper : IDataSqlMapper
{
	private static readonly ConditionalWeakTable<DbDataReader, ReaderPlans> _readerPlans = [];
	private static readonly ConcurrentDictionary<Type, TypeMetadata> _typeMetadataCache = new();
	private static readonly ConcurrentDictionary<PropertyInfo, Action<object, object?>> _setterCache = new();
	private static readonly ConcurrentDictionary<ConstructorInfo, Func<object?[], object>> _ctorDelegateCache = new();
	private static readonly ConcurrentDictionary<Type, Func<object>> _activatorCache = new();
	private static readonly ConcurrentDictionary<ConstructorInfo, HashSet<string>> _ctorParamNamesCache = new();

	/// <inheritdoc/>
	[RequiresDynamicCode("Materialising a projection compiles the selector expression at run time.")]
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public TResult MapToResult<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class =>
		MapToResult(query, reader, projectionLayout: null);

	/// <inheritdoc/>
	[RequiresDynamicCode("Materialising a projection compiles the selector expression at run time.")]
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public TResult MapToResult<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		IReadOnlyList<int>? projectionLayout)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(reader);

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		// Server-side evaluation: the SQL already projected the result columns
		// with proper aliases. Map directly to TResult without creating an
		// intermediate TData entity.
		if (query.SelectorEvaluation == SelectorEvaluation.Server)
		{
			// A scalar projection: a member (p => p.Name) is read by its column name, resolved once per reader;
			// any other expression (arithmetic, a function, an aggregate) is the only column of the result set.
			if (ScalarTypes.IsScalar(typeof(TResult)))
			{
				int ordinal = query.Selector.Body is MemberExpression scalarMember
					? plans.GetScalarOrdinal(scalarMember.Member, reader)
					: 0;
				return DataScalarConverter.Convert<TResult>(reader.GetValue(ordinal));
			}

			// A record (the entity itself, or a declared result type) reads through its generated metadata; any other
			// type is a projection built from the selector.
			return DataRecords.TryGet(typeof(TResult), out _)
				? ReadRecord<TResult>(plans, reader)
				: MapEntity<TResult>(plans, reader);
		}

		// Client-side evaluation: all entity columns were selected.
		// Materialize entities first, then apply the selector in memory.
		// This supports extension methods, complex transformations, and
		// any projection that cannot be translated to SQL.

		// Multi-parameter selector (joins): materialize each entity from the
		// flat reader and invoke the selector with all of them.
		if (query.Selector.Parameters.Count > 1)
		{
			MultiSelectorPlan multi = plans.GetMultiSelectorPlan(query.Selector, reader, projectionLayout ?? []);
			return (TResult)multi.Invoke(reader);
		}

		TData entity = ReadRecord<TData>(plans, reader);

		Func<TData, TResult>? projector = plans.GetProjector<TData, TResult>(query.Selector);

		// Identity projection: no work to do beyond the materialised entity.
		return projector is null ? (TResult)(object)entity : projector(entity);
	}

	/// <inheritdoc/>
	[RequiresDynamicCode("Materialising a row compiles property setters and constructor factories at run time.")]
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public TResult MapToResult<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		Type resultType = typeof(TResult);

		if (ScalarTypes.IsScalar(resultType))
		{
			return MapScalar<TResult>(reader);
		}

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		return ReadRecord<TResult>(plans, reader);
	}

	/// <summary>Reads one row into the data record <typeparamref name="T"/> through its generated metadata.</summary>
	private static T ReadRecord<T>(ReaderPlans plans, DbDataReader reader)
	{
		DataRecordMetadata<T> metadata = DataRecords.Get<T>();
		return metadata.Read(reader, plans.GetRecordPlan(metadata, reader, 0, -1));
	}

	/// <summary>
	/// Materialises one row into <typeparamref name="TResult"/> using the reader's plan.
	/// A value type stays boxed while its properties are set, so the compiled setters
	/// mutate that instance rather than a copy; the cast unboxes it.
	/// </summary>
	[RequiresDynamicCode("Materialising a row compiles property setters and constructor factories at run time.")]
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	private static TResult MapEntity<TResult>(ReaderPlans plans, DbDataReader reader) =>
		(TResult)plans.GetRowPlan(typeof(TResult), reader, forceParameterless: false).Materialize(reader);

	/// <inheritdoc/>
	public TResult MapToScalar<TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);
		return MapScalar<TResult>(reader);
	}

	private static TResult MapScalar<TResult>(DbDataReader reader) =>
		DataScalarConverter.Convert<TResult>(reader.GetValue(0));

	private static Dictionary<string, int> BuildColumnLookup(DbDataReader reader, int start = 0, int end = -1)
	{
		end = end < 0 ? reader.FieldCount : end;
		var columns = new Dictionary<string, int>(end - start, StringComparer.OrdinalIgnoreCase);
		for (int i = start; i < end; i++)
		{
			columns.TryAdd(reader.GetName(i), i);
		}

		return columns;
	}

	private static ConstructorInfo? SelectConstructor(TypeMetadata metadata, Dictionary<string, int> columns)
	{
		ConstructorInfo? best = null;
		int bestScore = -1;

		foreach (ConstructorInfo ctor in metadata.Constructors)
		{
			ParameterInfo[] parameters = ctor.GetParameters();
			if (parameters.Length == 0)
			{
				continue;
			}

			bool matches = true;
			foreach (ParameterInfo param in parameters)
			{
				if (param.Name is null || ResolveOrdinal(metadata, columns, param.Name) < 0)
				{
					matches = false;
					break;
				}
			}

			if (matches && parameters.Length > bestScore)
			{
				best = ctor;
				bestScore = parameters.Length;
			}
		}

		return best;
	}

	/// <summary>
	/// Resolves a constructor parameter name to a column ordinal: the column of the property that shares the
	/// parameter's name first (<see cref="EntityColumns"/>), then a column named like the parameter. Returns -1 when
	/// neither matches.
	/// </summary>
	private static int ResolveOrdinal(TypeMetadata metadata, Dictionary<string, int> columns, string parameterName)
	{
		if (metadata.PropertyByName.TryGetValue(parameterName, out PropertyInfo? property)
			&& columns.TryGetValue(EntityColumns.GetColumnName(property)!, out int ordinal))
		{
			return ordinal;
		}

		return columns.TryGetValue(parameterName, out ordinal) ? ordinal : -1;
	}

	[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static RowPlan BuildRowPlan(Type resultType, DbDataReader reader, bool forceParameterless, int start = 0, int end = -1)
	{
		end = end < 0 ? reader.FieldCount : end;
		TypeMetadata metadata = GetOrCreateTypeMetadata(resultType);
		Dictionary<string, int> columns = BuildColumnLookup(reader, start, end);

		Func<object?[], object>? factory = null;
		int[] ctorOrdinals = [];
		Type[] ctorTypes = [];
		string[] ctorNames = [];
		HashSet<string>? ctorParamNames = null;

		if (!forceParameterless && !metadata.HasParameterlessConstructor)
		{
			ConstructorInfo constructor = SelectConstructor(metadata, columns)
				?? throw new InvalidOperationException(
					$"No suitable public constructor was found for '{resultType.FullName}'.");

			ParameterInfo[] parameters = constructor.GetParameters();
			ctorOrdinals = new int[parameters.Length];
			ctorTypes = new Type[parameters.Length];
			ctorNames = new string[parameters.Length];

			for (int i = 0; i < parameters.Length; i++)
			{
				ParameterInfo parameter = parameters[i];
				int ordinal = parameter.Name is null ? -1 : ResolveOrdinal(metadata, columns, parameter.Name);

				ctorOrdinals[i] = ordinal >= 0
					? ordinal
					: throw new InvalidOperationException(
						$"Constructor parameter '{parameter.Name}' could not be resolved to a column.");

				ctorTypes[i] = parameter.ParameterType;
				ctorNames[i] = parameter.Name!;
			}

			factory = GetCompiledCtorFactory(constructor);
			ctorParamNames = GetCachedCtorParamNames(constructor);
		}

		List<PropertyBinding> bindings = [];

		for (int i = start; i < end; i++)
		{
			string columnName = reader.GetName(i);

			// The mapped column name first, then the property name (EntityColumns).
			if (!metadata.PropertyByColumnName.TryGetValue(columnName, out PropertyInfo? property)
				&& !metadata.PropertyByName.TryGetValue(columnName, out property))
			{
				continue;
			}

			if (!property.CanWrite || ctorParamNames?.Contains(property.Name) == true)
			{
				continue;
			}

			bindings.Add(new PropertyBinding(i, property.PropertyType, GetCompiledSetter(property)));
		}

		// A type that receives no column would come back as a default instance, indistinguishable from real data.
		if (factory is null && bindings.Count == 0 && !forceParameterless)
		{
			throw new InvalidOperationException(
				$"No column of the result set maps to a writable property of '{resultType.FullName}'. " +
				"Name the columns after the properties, or map them with [Column].");
		}

		return new RowPlan(
			factory,
			factory is null ? GetCompiledActivator(resultType) : null,
			ctorOrdinals,
			ctorTypes,
			ctorNames,
			[.. bindings]);
	}

	[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static Action<object, object?> GetCompiledSetter(PropertyInfo property) =>
		_setterCache.GetOrAdd(property, static prop =>
		{
			ParameterExpression instance = Expression.Parameter(typeof(object), "instance");
			ParameterExpression value = Expression.Parameter(typeof(object), "value");

			// For value types, use Unbox to get a managed pointer into the box,
			// allowing in-place mutation. Convert would copy the struct out of
			// the box and discard changes.
			Expression castInstance = prop.DeclaringType!.IsValueType
				? Expression.Unbox(instance, prop.DeclaringType!)
				: Expression.Convert(instance, prop.DeclaringType!);

			UnaryExpression castValue = Expression.Convert(value, prop.PropertyType);
			BinaryExpression setExpr = Expression.Assign(Expression.Property(castInstance, prop), castValue);
			return Expression.Lambda<Action<object, object?>>(setExpr, instance, value).Compile();
		});

	[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static Func<object> GetCompiledActivator(Type type) =>
		_activatorCache.GetOrAdd(type, static t =>
			Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(t), typeof(object))).Compile());

	[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static Func<object?[], object> GetCompiledCtorFactory(ConstructorInfo constructor) =>
		_ctorDelegateCache.GetOrAdd(constructor, static ctor =>
		{
			ParameterExpression argsParam = Expression.Parameter(typeof(object?[]), "args");
			ParameterInfo[] ctorParams = ctor.GetParameters();
			var argExpressions = new Expression[ctorParams.Length];
			for (int i = 0; i < ctorParams.Length; i++)
			{
				BinaryExpression index = Expression.ArrayIndex(argsParam, Expression.Constant(i));
				argExpressions[i] = Expression.Convert(index, ctorParams[i].ParameterType);
			}

			NewExpression newExpr = Expression.New(ctor, argExpressions);
			UnaryExpression body = Expression.Convert(newExpr, typeof(object));
			return Expression.Lambda<Func<object?[], object>>(body, argsParam).Compile();
		});

	/// <remarks>
	/// The metadata is built before it reaches the cache rather than inside a factory delegate. The
	/// parameter annotation below already states the requirement, but a <see langword="static"/> lambda
	/// handed to <c>GetOrAdd</c> is a separate method whose own parameter carries no annotation, so the
	/// requirement stops at the delegate boundary and the trimmer reports IL2070. Reflecting directly on
	/// the annotated parameter makes the guarantee real instead of asserted.
	/// </remarks>
	private static TypeMetadata GetOrCreateTypeMetadata(
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties
			| DynamicallyAccessedMemberTypes.PublicConstructors
			| DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type type)
	{
		if (_typeMetadataCache.TryGetValue(type, out TypeMetadata? cached))
		{
			return cached;
		}

		return _typeMetadataCache.GetOrAdd(type, Build(type));

		static TypeMetadata Build(
			[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties
				| DynamicallyAccessedMemberTypes.PublicConstructors
				| DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type t)
		{
			PropertyInfo[] properties = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
			var propertyByName = new Dictionary<string, PropertyInfo>(properties.Length, StringComparer.OrdinalIgnoreCase);
			var propertyByColumnName = new Dictionary<string, PropertyInfo>(properties.Length, StringComparer.OrdinalIgnoreCase);
			foreach (PropertyInfo prop in properties)
			{
				// The builder's rule: [Column] name, else the property name; [NotMapped] is never bound.
				if (EntityColumns.GetColumnName(prop) is not { } column)
				{
					continue;
				}

				propertyByName.TryAdd(prop.Name, prop);
				propertyByColumnName.TryAdd(column, prop);
			}

			ConstructorInfo[] constructors = t.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
			bool hasParameterlessCtor = t.IsValueType || t.GetConstructor(Type.EmptyTypes) is not null;

			return new TypeMetadata(propertyByName, propertyByColumnName, constructors, hasParameterlessCtor);
		}
	}

	private static HashSet<string> GetCachedCtorParamNames(ConstructorInfo constructor) =>
		_ctorParamNamesCache.GetOrAdd(constructor, static ctor =>
		{
			ParameterInfo[] parameters = ctor.GetParameters();
			var names = new HashSet<string>(parameters.Length, StringComparer.OrdinalIgnoreCase);
			foreach (ParameterInfo p in parameters)
			{
				if (p.Name is not null)
				{
					names.Add(p.Name);
				}
			}

			return names;
		});

	/// <summary>The reflection facts about a result type, resolved once per type.</summary>
	private sealed record TypeMetadata(
		Dictionary<string, PropertyInfo> PropertyByName,
		Dictionary<string, PropertyInfo> PropertyByColumnName,
		ConstructorInfo[] Constructors,
		bool HasParameterlessConstructor);

	/// <summary>A column bound to a writable property, with its compiled setter.</summary>
	private readonly record struct PropertyBinding(int Ordinal, Type TargetType, Action<object, object?> Setter);

	/// <summary>
	/// Everything needed to turn the reader's current row into one instance of a result type:
	/// resolved ordinals, a compiled factory and the compiled setter for each bound column.
	/// </summary>
	private sealed class RowPlan(
		Func<object?[], object>? factory,
		Func<object>? activator,
		int[] ctorOrdinals,
		Type[] ctorTypes,
		string[] ctorNames,
		PropertyBinding[] bindings)
	{
		public object Materialize(DbDataReader reader)
		{
			object instance;

			if (factory is not null)
			{
				object?[] args = new object?[ctorOrdinals.Length];
				for (int i = 0; i < args.Length; i++)
				{
					object value = reader.GetValue(ctorOrdinals[i]);
					if (value == DBNull.Value && ctorTypes[i].IsValueType && Nullable.GetUnderlyingType(ctorTypes[i]) is null)
					{
						throw new InvalidCastException(
							$"Column '{reader.GetName(ctorOrdinals[i])}' is NULL, but constructor parameter '{ctorNames[i]}' " +
							$"of type '{ctorTypes[i]}' cannot hold null. Declare the parameter nullable.");
					}

					args[i] = DataScalarConverter.Convert(value, ctorTypes[i]);
				}

				instance = factory(args);
			}
			else
			{
				instance = activator!();
			}

			foreach (PropertyBinding binding in bindings)
			{
				object value = reader.GetValue(binding.Ordinal);
				if (value == DBNull.Value)
				{
					continue;
				}

				binding.Setter(instance, DataScalarConverter.Convert(value, binding.TargetType));
			}

			return instance;
		}
	}

	/// <summary>
	/// A join projection: one plan per selector parameter plus the compiled selector itself,
	/// invoked through a typed adapter rather than <see cref="Delegate.DynamicInvoke"/>.
	/// </summary>
	private sealed class MultiSelectorPlan(Func<object?[], object> invoker, ParameterPlan[] parameters)
	{
		public object Invoke(DbDataReader reader)
		{
			object?[] args = new object?[parameters.Length];
			for (int i = 0; i < args.Length; i++)
			{
				args[i] = parameters[i].Materialize(reader);
			}

			return invoker(args);
		}
	}

	/// <summary>One parameter of a join projection: a scalar, an entity, or absent from the result set.</summary>
	private sealed class ParameterPlan(DataRecordMetadata? metadata, DataRecordPlan? plan, Type? scalarType, object? missing, int ordinal = 0)
	{
		public object? Materialize(DbDataReader reader) =>
			scalarType is not null ? DataScalarConverter.Convert(reader.GetValue(ordinal), scalarType)
			: metadata is not null ? metadata.ReadObject(reader, plan!)
			: missing;
	}

	/// <summary>
	/// The plans built for one <see cref="DbDataReader"/>. A reader's column shape is fixed for the
	/// life of its result set, so everything here is resolved on the first row and reused for the rest.
	/// A reader is not thread-safe, so neither is this.
	/// </summary>
	private sealed class ReaderPlans
	{
		private readonly Dictionary<Type, RowPlan> _rows = [];
		private readonly Dictionary<(DataRecordMetadata Metadata, int Start, int End), DataRecordPlan> _recordPlans = [];
		private readonly Dictionary<MemberInfo, int> _scalarOrdinals = [];
		private readonly Dictionary<LambdaExpression, object?> _projectors = new(ReferenceEqualityComparer.Instance);
		private readonly Dictionary<LambdaExpression, MultiSelectorPlan> _multiSelectors = new(ReferenceEqualityComparer.Instance);

		/// <summary>
		/// Compiled selectors shared by every reader, keyed by the selector instance. Compiling a
		/// lambda costs hundreds of microseconds — more than materialising a hundred rows — and a
		/// query kept in a static field, or a compiled query, hands the same instance to every
		/// execution. The table lets the instance go once the query does.
		/// </summary>
		private static readonly ConditionalWeakTable<LambdaExpression, StrongBox<Delegate?>> _sharedProjectors = [];
		private static readonly ConditionalWeakTable<LambdaExpression, Func<object?[], object>> _sharedInvokers = [];
		private string[] _shape = [];

		/// <summary>
		/// Discards the plans when the reader no longer has the column shape they were built for.
		/// A reader instance does not always mean one result set: <see cref="DbDataReader.NextResult"/>
		/// moves to a new shape, and providers such as Npgsql hand back the same reader object for
		/// every command on a connection. Everything cached here except the projections is bound to
		/// ordinals, so a changed shape has to invalidate it.
		/// </summary>
		public void EnsureShape(DbDataReader reader)
		{
			int count = reader.FieldCount;
			string[] shape = _shape;

			if (shape.Length == count)
			{
				int i = 0;
				while (i < count && string.Equals(shape[i], reader.GetName(i), StringComparison.Ordinal))
				{
					i++;
				}

				if (i == count)
				{
					return;
				}
			}

			var names = new string[count];
			for (int i = 0; i < count; i++)
			{
				names[i] = reader.GetName(i);
			}

			_shape = names;
			_rows.Clear();
			_recordPlans.Clear();
			_scalarOrdinals.Clear();
			_multiSelectors.Clear();

			// Projections are a function of the selector alone, not of the column shape.
		}

		[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		public RowPlan GetRowPlan(Type resultType, DbDataReader reader, bool forceParameterless)
		{
			if (!_rows.TryGetValue(resultType, out RowPlan? plan))
			{
				plan = BuildRowPlan(resultType, reader, forceParameterless);
				_rows[resultType] = plan;
			}

			return plan;
		}

		/// <summary>The plan of a record over the columns <c>[start, end)</c> of this reader, built once per shape.</summary>
		public DataRecordPlan GetRecordPlan(DataRecordMetadata metadata, DbDataReader reader, int start, int end)
		{
			if (!_recordPlans.TryGetValue((metadata, start, end), out DataRecordPlan? plan))
			{
				plan = DataRecordPlan.Create(metadata, reader, start, end);
				_recordPlans[(metadata, start, end)] = plan;
			}

			return plan;
		}

		public int GetScalarOrdinal(MemberInfo member, DbDataReader reader)
		{
			if (!_scalarOrdinals.TryGetValue(member, out int ordinal))
			{
				string columnName = member is PropertyInfo property
					? EntityColumns.GetColumnName(property) ?? member.Name
					: member.Name;

				ordinal = reader.GetOrdinal(columnName);
				_scalarOrdinals[member] = ordinal;
			}

			return ordinal;
		}

		/// <summary>
		/// Returns the compiled projection for a single-parameter selector, or <see langword="null"/>
		/// when the selector is the identity and the materialised entity can be returned as-is.
		/// </summary>
		[RequiresDynamicCode("Compiles the selector expression at run time.")]
		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		public Func<TData, TResult>? GetProjector<TData, TResult>(LambdaExpression selector)
			where TData : class
		{
			if (_projectors.TryGetValue(selector, out object? cached))
			{
				return (Func<TData, TResult>?)cached;
			}

			if (_sharedProjectors.TryGetValue(selector, out StrongBox<Delegate?>? shared))
			{
				_projectors[selector] = shared.Value;
				return (Func<TData, TResult>?)shared.Value;
			}

			if (selector is not Expression<Func<TData, TResult>> typedSelector)
			{
				ParameterExpression parameter = selector.Parameters[0];
				if (!parameter.Type.IsAssignableTo(typeof(TData)))
				{
					throw new InvalidOperationException("Selector parameter type must match the data type.");
				}

				Expression body = selector.Body;
				if (body.Type != typeof(TResult))
				{
					body = Expression.Convert(body, typeof(TResult));
				}

				typedSelector = Expression.Lambda<Func<TData, TResult>>(body, parameter);
			}

			// Identity short-circuit: no projection needed.
			Func<TData, TResult>? projector =
				typedSelector.Body is ParameterExpression && typeof(TResult) == typeof(TData)
					? null
					: typedSelector.Compile();

			_projectors[selector] = projector;
			_sharedProjectors.AddOrUpdate(selector, new StrongBox<Delegate?>(projector));
			return projector;
		}

		[RequiresDynamicCode("Compiles the selector expression at run time.")]
		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		public MultiSelectorPlan GetMultiSelectorPlan(LambdaExpression selector, DbDataReader reader, IReadOnlyList<int> layout)
		{
			if (_multiSelectors.TryGetValue(selector, out MultiSelectorPlan? plan))
			{
				return plan;
			}

			var parameters = new ParameterPlan[selector.Parameters.Count];
			bool windowed = layout.Count == parameters.Length;
			for (int i = 0; i < parameters.Length; i++)
			{
				parameters[i] = windowed
					? BuildParameterPlan(selector.Parameters[i].Type, reader, layout[i], i + 1 < layout.Count ? layout[i + 1] : reader.FieldCount)
					: BuildParameterPlan(selector.Parameters[i].Type, reader, 0, -1);
			}

			if (!_sharedInvokers.TryGetValue(selector, out Func<object?[], object>? invoker))
			{
				invoker = BuildInvoker(selector);
				_sharedInvokers.AddOrUpdate(selector, invoker);
			}

			plan = new MultiSelectorPlan(invoker, parameters);
			_multiSelectors[selector] = plan;
			return plan;
		}

		[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		private ParameterPlan BuildParameterPlan(Type parameterType, DbDataReader reader, int start, int end)
		{
			bool windowed = end >= 0;
			end = windowed ? end : reader.FieldCount;

			if (ScalarTypes.IsScalar(parameterType))
			{
				return new ParameterPlan(metadata: null, plan: null, parameterType, missing: null, ordinal: start);
			}

			DataRecordMetadata metadata = DataRecords.Get(parameterType);

			// A parameter whose entity contributes no column to the result set is not present
			// in the join at all; it yields null, or the default for a value type.
			for (int i = start; i < end; i++)
			{
				string columnName = reader.GetName(i);
				if (metadata.Columns.Any(column =>
					string.Equals(column.ColumnName, columnName, StringComparison.OrdinalIgnoreCase)
					|| string.Equals(column.PropertyName, columnName, StringComparison.OrdinalIgnoreCase)))
				{
					return new ParameterPlan(metadata, GetRecordPlan(metadata, reader, start, windowed ? end : -1), scalarType: null, missing: null);
				}
			}

			return new ParameterPlan(
				metadata: null,
				plan: null,
				scalarType: null,
				parameterType.IsValueType ? metadata.ReadObject(reader, DataRecordPlan.Unbound(metadata)) : null);
		}

		/// <summary>
		/// Wraps a multi-parameter selector in a <c>Func&lt;object?[], object&gt;</c> adapter so a row
		/// costs one delegate call rather than a <see cref="Delegate.DynamicInvoke"/> per row.
		/// </summary>
		[RequiresDynamicCode("Builds and compiles an expression tree at run time; the generated delegate cannot be produced ahead of time.")]
		private static Func<object?[], object> BuildInvoker(LambdaExpression selector)
		{
			ParameterExpression args = Expression.Parameter(typeof(object?[]), "args");
			var arguments = new Expression[selector.Parameters.Count];

			for (int i = 0; i < arguments.Length; i++)
			{
				BinaryExpression element = Expression.ArrayIndex(args, Expression.Constant(i));
				arguments[i] = Expression.Convert(element, selector.Parameters[i].Type);
			}

			UnaryExpression body = Expression.Convert(Expression.Invoke(selector, arguments), typeof(object));
			return Expression.Lambda<Func<object?[], object>>(body, args).Compile();
		}
	}
}
