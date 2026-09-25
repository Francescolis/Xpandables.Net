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
/// <para>A result type is materialised by a plan compiled for it and for the shape of the result set — the names and
/// types of its columns. The plan calls the constructor, reads each bound column with the reader's typed getter
/// when the column's type is the member's (no boxing), converts it otherwise, and sets the properties; a row costs
/// one delegate call. Plans are shared by every reader of the same shape, in a bounded cache.</para>
/// <para><see cref="CreateMaterializer{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader)"/> resolves the
/// plan once for a reader, which is what <see cref="DataRepository{TData}"/> does; the <c>MapToResult</c>
/// overloads resolve it per row, through a table attached to the reader.</para>
/// <para>A client-side projection is compiled once per selector structure: selectors that differ only in the
/// values they capture (a query rebuilt per call) share the compiled code, the values being bound per selector.</para>
/// </remarks>
public sealed class DataSqlMapper : IDataSqlMapper
{
	// ponytail: the caches below clear themselves when full. A workload with more shapes than this recompiles on
	// every overflow; an LRU is the upgrade if that is ever measured.
	private const int PlanCapacity = 1024;

	private static readonly ConditionalWeakTable<DbDataReader, ReaderPlans> _readerPlans = [];
	private static readonly ConcurrentDictionary<Type, TypeMetadata> _typeMetadataCache = new();
	private static readonly BoundedCache<RowPlanKey, RowPlan> _rowPlans = new(PlanCapacity);
	private static readonly ConcurrentDictionary<MemberInfo, string> _columnNames = new();
	private static readonly ConcurrentDictionary<Type, Func<object>> _activatorCache = new();

	private static readonly MethodInfo IsDBNullMethod = typeof(DbDataReader).GetMethod(nameof(DbDataReader.IsDBNull), [typeof(int)])!;
	private static readonly MethodInfo GetValueMethod = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetValue), [typeof(int)])!;
	private static readonly MethodInfo ConvertMethod = typeof(DataScalarConverter).GetMethod(
		nameof(DataScalarConverter.Convert), BindingFlags.NonPublic | BindingFlags.Static, [typeof(object), typeof(Type)])!;

	/// <summary>The reader's typed getters, by the CLR type they return.</summary>
	private static readonly Dictionary<Type, MethodInfo> TypedGetters = new()
	{
		[typeof(bool)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetBoolean), [typeof(int)])!,
		[typeof(byte)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetByte), [typeof(int)])!,
		[typeof(char)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetChar), [typeof(int)])!,
		[typeof(short)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt16), [typeof(int)])!,
		[typeof(int)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt32), [typeof(int)])!,
		[typeof(long)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetInt64), [typeof(int)])!,
		[typeof(float)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetFloat), [typeof(int)])!,
		[typeof(double)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDouble), [typeof(int)])!,
		[typeof(decimal)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDecimal), [typeof(int)])!,
		[typeof(DateTime)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetDateTime), [typeof(int)])!,
		[typeof(Guid)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetGuid), [typeof(int)])!,
		[typeof(string)] = typeof(DbDataReader).GetMethod(nameof(DbDataReader.GetString), [typeof(int)])!,
	};

	/// <inheritdoc/>
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public TResult MapToResult<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(reader);

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		return plans.GetMaterializer(query, reader)(reader);
	}

	/// <inheritdoc/>
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public TResult MapToResult<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		if (IsScalarType(typeof(TResult)))
		{
			return MapScalar<TResult>(reader);
		}

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		return (TResult)plans.GetRowPlan(typeof(TResult), reader, forceParameterless: false).Materialize(reader);
	}

	/// <inheritdoc/>
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public Func<DbDataReader, TResult> CreateMaterializer<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(reader);

		return BuildMaterializer(query, reader, perReader: null);
	}

	/// <inheritdoc/>
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	public Func<DbDataReader, TResult> CreateMaterializer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		if (IsScalarType(typeof(TResult)))
		{
			return MapScalar<TResult>;
		}

		RowPlan plan = GetRowPlan(typeof(TResult), ReaderShape.Of(reader), reader, forceParameterless: false);
		return reader => (TResult)plan.Materialize(reader);
	}

	/// <inheritdoc/>
	public TResult MapToScalar<TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);
		return MapScalar<TResult>(reader);
	}

	private static TResult MapScalar<TResult>(DbDataReader reader) =>
		DataScalarConverter.Convert<TResult>(reader.GetValue(0));

	/// <summary>
	/// Resolves how a row of <paramref name="reader"/>'s result set becomes a <typeparamref name="TResult"/>: once,
	/// for the whole result set. <paramref name="perReader"/> holds the plans already resolved for this reader when
	/// rows are mapped one at a time.
	/// </summary>
	[RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	private static Func<DbDataReader, TResult> BuildMaterializer<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		ReaderPlans? perReader)
		where TData : class
	{
		ReaderShape shape = perReader?.Shape ?? ReaderShape.Of(reader);

		// Server-side evaluation: the SQL already projected the result columns with proper aliases. Map directly to
		// TResult without creating an intermediate TData entity.
		if (query.SelectorEvaluation == SelectorEvaluation.Server)
		{
			// A scalar member projection (p => p.Name) reads its column by name: the result set may hold it at any
			// ordinal.
			if (IsScalarType(typeof(TResult)) && query.Selector.Body is MemberExpression scalarMember)
			{
				int ordinal = reader.GetOrdinal(ColumnName(scalarMember.Member));
				return reader => DataScalarConverter.Convert<TResult>(reader.GetValue(ordinal));
			}

			RowPlan resultPlan = GetRowPlan(typeof(TResult), shape, reader, forceParameterless: false, perReader);
			return reader => (TResult)resultPlan.Materialize(reader);
		}

		// Client-side evaluation: the entity columns were selected. Materialise the entities, then apply the
		// selector in memory — extension methods, transformations, anything SQL cannot express.
		if (query.Selector.Parameters.Count > 1)
		{
			MultiSelectorPlan multi = BuildMultiSelectorPlan(query.Selector, shape, reader, perReader);
			return reader => (TResult)multi.Invoke(reader);
		}

		RowPlan entityPlan = GetRowPlan(typeof(TData), shape, reader, forceParameterless: false, perReader);
		Func<TData, TResult>? projector = SelectorCompiler.GetProjector<TData, TResult>(query.Selector);

		return projector is null
			? reader => (TResult)entityPlan.Materialize(reader)
			: reader => projector((TData)entityPlan.Materialize(reader));
	}

	private static bool IsScalarType(Type type)
	{
		if (type == typeof(string))
		{
			return true;
		}

		Type underlying = Nullable.GetUnderlyingType(type) ?? type;

		return underlying.IsPrimitive
			   || underlying.IsEnum
			   || underlying == typeof(Guid)
			   || underlying == typeof(DateTime)
			   || underlying == typeof(DateTimeOffset)
			   || underlying == typeof(decimal);
	}

	/// <summary>The column a member maps to: its <see cref="ColumnAttribute"/> name, or its own.</summary>
	private static string ColumnName(MemberInfo member) =>
		_columnNames.GetOrAdd(member, static member =>
			member is PropertyInfo property && property.GetCustomAttribute<ColumnAttribute>() is { Name: { } name }
				? name
				: member.Name);

	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static RowPlan GetRowPlan(Type resultType, ReaderShape shape, DbDataReader reader, bool forceParameterless, ReaderPlans? perReader = null)
	{
		if (perReader is not null)
		{
			return perReader.GetRowPlan(resultType, reader, forceParameterless);
		}

		return _rowPlans.GetOrAdd(
			new RowPlanKey(resultType, forceParameterless, shape),
			static key => BuildRowPlan(key.ResultType, key.Shape, key.ForceParameterless));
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
	/// Resolves a constructor parameter name to a column ordinal, matching the column name
	/// directly first and then the <see cref="ColumnAttribute"/> name of the property that
	/// shares the parameter's name. Returns -1 when neither matches.
	/// </summary>
	private static int ResolveOrdinal(TypeMetadata metadata, Dictionary<string, int> columns, string parameterName)
	{
		if (columns.TryGetValue(parameterName, out int ordinal))
		{
			return ordinal;
		}

		return metadata.PropertyByName.TryGetValue(parameterName, out PropertyInfo? property)
			&& columns.TryGetValue(ColumnName(property), out ordinal)
			? ordinal
			: -1;
	}

	/// <summary>
	/// Compiles the materialisation of <paramref name="resultType"/> from a result set of <paramref name="shape"/>:
	/// the constructor call and one assignment per bound column, each column read with the reader's typed getter
	/// when its type is the member's.
	/// </summary>
	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static RowPlan BuildRowPlan(Type resultType, ReaderShape shape, bool forceParameterless)
	{
		TypeMetadata metadata = GetOrCreateTypeMetadata(resultType);
		Dictionary<string, int> columns = shape.ColumnLookup();
		ParameterExpression reader = Expression.Parameter(typeof(DbDataReader), "reader");
		ParameterExpression instance = Expression.Variable(resultType, "instance");

		Expression creation;
		HashSet<string>? ctorParamNames = null;

		if (!forceParameterless && !metadata.HasParameterlessConstructor)
		{
			ConstructorInfo constructor = SelectConstructor(metadata, columns)
				?? throw new InvalidOperationException(
					$"No suitable public constructor was found for '{resultType.FullName}'.");

			ParameterInfo[] parameters = constructor.GetParameters();
			var arguments = new Expression[parameters.Length];
			ctorParamNames = new HashSet<string>(parameters.Length, StringComparer.OrdinalIgnoreCase);

			for (int i = 0; i < parameters.Length; i++)
			{
				ParameterInfo parameter = parameters[i];
				int ordinal = parameter.Name is null ? -1 : ResolveOrdinal(metadata, columns, parameter.Name);
				if (ordinal < 0)
				{
					throw new InvalidOperationException(
						$"Constructor parameter '{parameter.Name}' could not be resolved to a column.");
				}

				_ = ctorParamNames.Add(parameter.Name!);

				// A null column gives the parameter its default.
				arguments[i] = Expression.Condition(
					Expression.Call(reader, IsDBNullMethod, Expression.Constant(ordinal)),
					Expression.Default(parameter.ParameterType),
					ReadColumn(reader, ordinal, parameter.ParameterType, shape.Types[ordinal]));
			}

			creation = Expression.New(constructor, arguments);
		}
		else
		{
			creation = Expression.New(resultType);
		}

		var body = new List<Expression> { Expression.Assign(instance, creation) };
		ParameterExpression value = Expression.Variable(typeof(object), "value");

		for (int i = 0; i < shape.Names.Length; i++)
		{
			string columnName = shape.Names[i];

			// Try property name first, then fall back to ColumnAttribute name.
			if (!metadata.PropertyByName.TryGetValue(columnName, out PropertyInfo? property)
				&& !metadata.PropertyByColumnName.TryGetValue(columnName, out property))
			{
				continue;
			}

			if (!property.CanWrite || ctorParamNames?.Contains(property.Name) == true)
			{
				continue;
			}

			MemberExpression target = Expression.Property(instance, property);

			if (!property.PropertyType.IsValueType || shape.BoxedStorage)
			{
				// A reference is read once: GetValue does not box it, and DBNull is told from the value itself
				// rather than by a second call to the reader. So is every value of a reader that stores them boxed
				// (a DataTableReader), for which GetValue is the cheapest read.
				body.Add(Expression.Assign(value, Expression.Call(reader, GetValueMethod, Expression.Constant(i))));
				body.Add(Expression.IfThen(
					Expression.Not(Expression.TypeIs(value, typeof(DBNull))),
					Expression.Assign(target, IsStoredAs(property.PropertyType, shape.Types[i])
						// Unboxed as stored, then converted: a boxed int does not unbox as a nullable enum.
						? Expression.Convert(Expression.Convert(value, shape.Types[i]!), property.PropertyType)
						: Expression.Convert(
							Expression.Call(ConvertMethod, value, Expression.Constant(property.PropertyType, typeof(Type))),
							property.PropertyType))));
				continue;
			}

			// A null column leaves the property as the constructor set it.
			body.Add(Expression.IfThen(
				Expression.Not(Expression.Call(reader, IsDBNullMethod, Expression.Constant(i))),
				Expression.Assign(target, ReadColumn(reader, i, property.PropertyType, shape.Types[i]))));
		}

		body.Add(Expression.Convert(instance, typeof(object)));

		Func<DbDataReader, object> materialize = Expression
			.Lambda<Func<DbDataReader, object>>(Expression.Block([instance, value], body), reader)
			.Compile();

		return new RowPlan(materialize);
	}

	/// <summary>
	/// Reads the non-null column <paramref name="ordinal"/> as <paramref name="target"/>: with the reader's typed
	/// getter when the column's type is the target's (or an enum's underlying type), through
	/// <see cref="DataScalarConverter"/> otherwise — which keeps the provider widening (<c>long</c> to <c>int</c>,
	/// text to <see cref="Guid"/>) and the wrapper conversions.
	/// </summary>
	private static Expression ReadColumn(ParameterExpression reader, int ordinal, Type target, Type? fieldType)
	{
		Type underlying = Nullable.GetUnderlyingType(target) ?? target;
		Type direct = underlying.IsEnum ? Enum.GetUnderlyingType(underlying) : underlying;

		if (fieldType == direct && TypedGetters.TryGetValue(direct, out MethodInfo? getter))
		{
			Expression read = Expression.Call(reader, getter, Expression.Constant(ordinal));
			return read.Type == target ? read : Expression.Convert(read, target);
		}

		return Expression.Convert(
			Expression.Call(
				ConvertMethod,
				Expression.Call(reader, GetValueMethod, Expression.Constant(ordinal)),
				Expression.Constant(target, typeof(Type))),
			target);
	}

	/// <summary>
	/// Whether a boxed value of <paramref name="fieldType"/> unboxes as <paramref name="target"/>: the same type, its
	/// nullable form, or an enum of that underlying type.
	/// </summary>
	private static bool IsStoredAs(Type target, Type? fieldType)
	{
		Type underlying = Nullable.GetUnderlyingType(target) ?? target;
		return fieldType is not null
			&& (fieldType == underlying || underlying.IsEnum && Enum.GetUnderlyingType(underlying) == fieldType);
	}

	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static Func<object> GetCompiledActivator(Type type) =>
		_activatorCache.GetOrAdd(type, static t =>
			Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(t), typeof(object))).Compile());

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
				propertyByName.TryAdd(prop.Name, prop);

				// Also index by ColumnAttribute.Name so that the mapper can resolve
				// database column names that differ from the CLR property name.
				propertyByColumnName.TryAdd(ColumnName(prop), prop);
			}

			ConstructorInfo[] constructors = t.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
			bool hasParameterlessCtor = t.IsValueType || t.GetConstructor(Type.EmptyTypes) is not null;

			return new TypeMetadata(propertyByName, propertyByColumnName, constructors, hasParameterlessCtor);
		}
	}

	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static MultiSelectorPlan BuildMultiSelectorPlan(LambdaExpression selector, ReaderShape shape, DbDataReader reader, ReaderPlans? perReader)
	{
		var parameters = new ParameterPlan[selector.Parameters.Count];
		for (int i = 0; i < parameters.Length; i++)
		{
			parameters[i] = BuildParameterPlan(selector.Parameters[i].Type, shape, reader, perReader);
		}

		return new MultiSelectorPlan(SelectorCompiler.GetInvoker(selector), parameters);
	}

	[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
	private static ParameterPlan BuildParameterPlan(Type parameterType, ReaderShape shape, DbDataReader reader, ReaderPlans? perReader)
	{
		if (IsScalarType(parameterType))
		{
			return new ParameterPlan(row: null, parameterType, missing: null);
		}

		TypeMetadata metadata = GetOrCreateTypeMetadata(parameterType);

		// A parameter whose entity contributes no column to the result set is not present
		// in the join at all; it yields null, or the default for a value type.
		foreach (string columnName in shape.Names)
		{
			if (metadata.PropertyByName.ContainsKey(columnName)
				|| metadata.PropertyByColumnName.ContainsKey(columnName))
			{
				return new ParameterPlan(
					GetRowPlan(parameterType, shape, reader, forceParameterless: true, perReader),
					scalarType: null,
					missing: null);
			}
		}

		return new ParameterPlan(
			row: null,
			scalarType: null,
			parameterType.IsValueType ? GetCompiledActivator(parameterType) : null);
	}

	/// <summary>The reflection facts about a result type, resolved once per type.</summary>
	private sealed record TypeMetadata(
		Dictionary<string, PropertyInfo> PropertyByName,
		Dictionary<string, PropertyInfo> PropertyByColumnName,
		ConstructorInfo[] Constructors,
		bool HasParameterlessConstructor);

	/// <summary>The compiled materialisation of one result type from one result-set shape.</summary>
	private sealed class RowPlan(Func<DbDataReader, object> materialize)
	{
		public object Materialize(DbDataReader reader) => materialize(reader);
	}

	/// <summary>A result type, and the shape of the result set it is read from: the key of a compiled plan.</summary>
	private readonly record struct RowPlanKey(Type ResultType, bool ForceParameterless, ReaderShape Shape);

	/// <summary>The names and field types of a result set's columns, compared by value.</summary>
	private sealed class ReaderShape : IEquatable<ReaderShape>
	{
		private readonly int _hash;

		private ReaderShape(string[] names, Type?[] types, bool boxedStorage)
		{
			Names = names;
			Types = types;
			BoxedStorage = boxedStorage;

			var hash = new HashCode();
			hash.Add(boxedStorage);
			for (int i = 0; i < names.Length; i++)
			{
				hash.Add(names[i], StringComparer.Ordinal);
				hash.Add(types[i]);
			}

			_hash = hash.ToHashCode();
		}

		public string[] Names { get; }

		public Type?[] Types { get; }

		/// <summary>Whether the reader holds its values boxed already (a <see cref="DataTableReader"/>).</summary>
		public bool BoxedStorage { get; }

		public static ReaderShape Of(DbDataReader reader)
		{
			int count = reader.FieldCount;
			string[] names = new string[count];
			Type?[] types = new Type?[count];
			for (int i = 0; i < count; i++)
			{
				names[i] = reader.GetName(i);
				types[i] = FieldType(reader, i);
			}

			return new ReaderShape(names, types, reader is DataTableReader);
		}

		/// <summary>Whether <paramref name="reader"/> still has this shape.</summary>
		public bool Matches(DbDataReader reader)
		{
			if (reader.FieldCount != Names.Length)
			{
				return false;
			}

			for (int i = 0; i < Names.Length; i++)
			{
				if (!string.Equals(Names[i], reader.GetName(i), StringComparison.Ordinal))
				{
					return false;
				}
			}

			return true;
		}

		public Dictionary<string, int> ColumnLookup()
		{
			var columns = new Dictionary<string, int>(Names.Length, StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < Names.Length; i++)
			{
				columns.TryAdd(Names[i], i);
			}

			return columns;
		}

		public bool Equals(ReaderShape? other)
		{
			if (other is null || other._hash != _hash || other.Names.Length != Names.Length || other.BoxedStorage != BoxedStorage)
			{
				return false;
			}

			for (int i = 0; i < Names.Length; i++)
			{
				if (!string.Equals(Names[i], other.Names[i], StringComparison.Ordinal) || Types[i] != other.Types[i])
				{
					return false;
				}
			}

			return true;
		}

		public override bool Equals(object? obj) => Equals(obj as ReaderShape);

		public override int GetHashCode() => _hash;

		// A provider that cannot tell a column's type before the first row (or at all) gets the converting read.
		private static Type? FieldType(DbDataReader reader, int ordinal)
		{
			try
			{
				return reader.GetFieldType(ordinal);
			}
			catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
			{
				return null;
			}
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
	private sealed class ParameterPlan(RowPlan? row, Type? scalarType, Func<object>? missing)
	{
		public object? Materialize(DbDataReader reader) =>
			scalarType is not null ? DataScalarConverter.Convert(reader.GetValue(0), scalarType)
			: row is not null ? row.Materialize(reader)
			: missing?.Invoke();
	}

	/// <summary>
	/// The plans resolved for one <see cref="DbDataReader"/>, for the <c>MapToResult</c> overloads that are called
	/// per row. A reader instance does not always mean one result set: <see cref="DbDataReader.NextResult"/> moves
	/// to a new shape, and providers such as Npgsql hand back the same reader object for every command on a
	/// connection; the plans are dropped when the shape changes. A reader is not thread-safe, so neither is this.
	/// </summary>
	private sealed class ReaderPlans
	{
		private readonly Dictionary<Type, RowPlan> _rows = [];
		private readonly Dictionary<Type, RowPlan> _parameterlessRows = [];

		// Weak on the query: a query built per call brings a new instance each time, and a reader object outlives
		// many executions (Npgsql reuses one per physical connection).
		private readonly ConditionalWeakTable<object, Delegate> _materializers = [];

		// The query of the previous row: rows are mapped one query at a time, so the lookup is a comparison. Weak,
		// like the table: the reader must not keep a query built per call alive.
		private readonly WeakReference<object?> _lastQuery = new(null);
		private Delegate? _lastMaterializer;

		public ReaderShape? Shape { get; private set; }

		public void EnsureShape(DbDataReader reader)
		{
			if (Shape is not null && Shape.Matches(reader))
			{
				return;
			}

			Shape = ReaderShape.Of(reader);
			_rows.Clear();
			_parameterlessRows.Clear();
			_materializers.Clear();
			_lastQuery.SetTarget(null);
			_lastMaterializer = null;
		}

		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		public RowPlan GetRowPlan(Type resultType, DbDataReader reader, bool forceParameterless)
		{
			Dictionary<Type, RowPlan> cache = forceParameterless ? _parameterlessRows : _rows;

			if (!cache.TryGetValue(resultType, out RowPlan? plan))
			{
				plan = DataSqlMapper.GetRowPlan(resultType, Shape ?? ReaderShape.Of(reader), reader, forceParameterless);
				cache[resultType] = plan;
			}

			return plan;
		}

		[RequiresUnreferencedCode("Reads members of the mapped type reflectively; the trimmer cannot see which members are used.")]
		public Func<DbDataReader, TResult> GetMaterializer<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
			IDataQuery<TData, TResult> query,
			DbDataReader reader)
			where TData : class
		{
			if (_lastMaterializer is Func<DbDataReader, TResult> last && _lastQuery.TryGetTarget(out object? lastQuery) && ReferenceEquals(lastQuery, query))
			{
				return last;
			}

			if (!_materializers.TryGetValue(query, out Delegate? cached) || cached is not Func<DbDataReader, TResult> materializer)
			{
				materializer = BuildMaterializer(query, reader, this);
				_materializers.AddOrUpdate(query, materializer);
			}

			_lastQuery.SetTarget(query);
			_lastMaterializer = materializer;
			return materializer;
		}
	}
}

/// <summary>
/// A cache that empties itself when it reaches its capacity, so that an unbounded stream of keys (query shapes,
/// selector structures) cannot grow it without limit.
/// </summary>
internal sealed class BoundedCache<TKey, TValue>(int capacity)
	where TKey : notnull
{
	private readonly ConcurrentDictionary<TKey, TValue> _items = new();

	public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
	{
		if (_items.TryGetValue(key, out TValue? value))
		{
			return value;
		}

		if (_items.Count >= capacity)
		{
			_items.Clear();
		}

		return _items.GetOrAdd(key, factory);
	}
}
