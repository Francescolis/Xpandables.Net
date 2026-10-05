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
/// <para>Records (entities and declared result types) are read by the row readers generated for
/// <see cref="DataRecordAttribute"/> types; projections to anonymous types and DTOs are compiled from the selector alone
/// (<c>SelectorCompiler</c>). Nothing reflects over the result type. Which constructor to call and which column feeds
/// which member is resolved once per result set: by <see cref="CreateRowMapper{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader, IReadOnlyList{int})"/>,
/// which the repository calls, into the row mapper it returns; by the <c>MapToResult</c> methods, which map one row,
/// into a plan attached to the reader in a <see cref="ConditionalWeakTable{TKey, TValue}"/>, so the plans are collected
/// with the reader they describe.</para>
/// </remarks>
public sealed class DataSqlMapper : IDataSqlMapper
{
	private static readonly ConditionalWeakTable<DbDataReader, ReaderPlans> _readerPlans = [];

	/// <inheritdoc/>
	public TResult MapToResult<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class =>
		MapToResult(query, reader, projectionLayout: null);

	/// <inheritdoc/>
	public TResult MapToResult<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		IReadOnlyList<int>? projectionLayout)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(reader);

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		// Server-side evaluation: the SQL already projected the result columns.
		if (query.SelectorEvaluation == SelectorEvaluation.Server)
		{
			// A scalar projection: a member (p => p.Name) is read by its column name, resolved once per reader;
			// any other expression (arithmetic, a function, an aggregate) is the only column of the result set.
			if (ScalarTypes.IsScalar(typeof(TResult)))
			{
				int ordinal = query.Selector.Body is MemberExpression scalarMember
					? plans.GetScalarOrdinal(scalarMember, reader)
					: 0;
				return DataScalarConverter.Convert<TResult>(reader.GetValue(ordinal));
			}

			// A record (the entity itself, or a declared result type) reads through its generated metadata; any other
			// result is a construction compiled from the selector.
			return query.Selector.Body is ParameterExpression || plans.IsRecord(typeof(TResult))
				? ReadRecord<TResult>(plans, reader)
				: plans.GetServerReader<TResult>(query.Selector)(reader);
		}

		// Client-side evaluation: all entity columns were selected. Materialize the entities, then apply the selector in
		// memory; this supports method calls, complex transformations, and any projection that cannot be translated.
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
	/// <remarks>The plans of the result set belong to the row mapper: no lookup by reader and no check of the column shape
	/// per row.</remarks>
	public Func<DbDataReader, TResult> CreateRowMapper<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		IReadOnlyList<int>? projectionLayout)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		ArgumentNullException.ThrowIfNull(reader);

		// Each piece is resolved once, here, without the per-reader plan tables MapToResult keeps.
		if (query.SelectorEvaluation == SelectorEvaluation.Server)
		{
			if (ScalarTypes.IsScalar(typeof(TResult)))
			{
				int ordinal = query.Selector.Body is MemberExpression scalarMember
					? ScalarOrdinal(scalarMember, reader)
					: 0;
				return row => DataRecordValue.Read<TResult>(row, ordinal);
			}

			return query.Selector.Body is ParameterExpression || DataRecords.TryGet(typeof(TResult), out _)
				? RecordMapper<TResult>(reader)
				: SelectorCompiler.Server<TResult>(query.Selector);
		}

		if (query.Selector.Parameters.Count > 1)
		{
			MultiSelectorPlan multi = new ReaderPlans().GetMultiSelectorPlan(query.Selector, reader, projectionLayout ?? []);
			return row => (TResult)multi.Invoke(row);
		}

		DataRecordMetadata<TData> metadata = DataRecords.Get<TData>();
		DataRecordPlan plan = DataRecordPlan.Create(metadata, reader, 0, -1);
		Func<TData, TResult>? projector = SelectorCompiler.Client<TData, TResult>(query.Selector);
		return projector is null
			? row => (TResult)(object)metadata.Read(row, plan)
			: row => projector(metadata.Read(row, plan));
	}

	/// <inheritdoc/>
	public Func<DbDataReader, TResult> CreateRowMapper<TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		return ScalarTypes.IsScalar(typeof(TResult))
			? static row => DataRecordValue.Read<TResult>(row, 0)
			: RecordMapper<TResult>(reader);
	}

	private static Func<DbDataReader, T> RecordMapper<T>(DbDataReader reader)
	{
		DataRecordMetadata<T> metadata = DataRecords.Get<T>();
		DataRecordPlan plan = DataRecordPlan.Create(metadata, reader, 0, -1);
		return row => metadata.Read(row, plan);
	}

	/// <summary>The ordinal of a scalar projection's member: its column name when its owner is a record, else its name.</summary>
	private static int ScalarOrdinal(MemberExpression member, DbDataReader reader)
	{
		string columnName = member.Member.Name;
		if (member.Expression is not null && DataRecords.TryGet(member.Expression.Type, out DataRecordMetadata? metadata))
		{
			foreach (DataColumnMetadata column in metadata.Columns)
			{
				if (column.PropertyName == member.Member.Name)
				{
					columnName = column.ColumnName;
					break;
				}
			}
		}

		return reader.GetOrdinal(columnName);
	}

	/// <inheritdoc/>
	public TResult MapToResult<TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);

		if (ScalarTypes.IsScalar(typeof(TResult)))
		{
			return MapScalar<TResult>(reader);
		}

		ReaderPlans plans = _readerPlans.GetOrCreateValue(reader);
		plans.EnsureShape(reader);

		return ReadRecord<TResult>(plans, reader);
	}

	/// <inheritdoc/>
	public TResult MapToScalar<TResult>(DbDataReader reader)
	{
		ArgumentNullException.ThrowIfNull(reader);
		return MapScalar<TResult>(reader);
	}

	private static TResult MapScalar<TResult>(DbDataReader reader) =>
		DataScalarConverter.Convert<TResult>(reader.GetValue(0));

	/// <summary>Reads one row into the data record <typeparamref name="T"/> through its generated metadata.</summary>
	private static T ReadRecord<T>(ReaderPlans plans, DbDataReader reader)
	{
		DataRecordMetadata<T> metadata = DataRecords.Get<T>();
		return metadata.Read(reader, plans.GetRecordPlan(metadata, reader, 0, -1));
	}

	/// <summary>A join projection: one plan per selector parameter plus the compiled selector.</summary>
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
	/// The plans built for one <see cref="DbDataReader"/>. A reader's column shape is fixed for the life of its result
	/// set, so everything here is resolved on the first row and reused for the rest. A reader is not thread-safe, so
	/// neither is this.
	/// </summary>
	private sealed class ReaderPlans
	{
		// Created when first needed: a reader usually needs one or two of them.
		private Dictionary<(DataRecordMetadata Metadata, int Start, int End), DataRecordPlan>? _recordPlans;
		private Dictionary<MemberInfo, int>? _scalarOrdinals;
		private Dictionary<LambdaExpression, Delegate?>? _projectors;
		private Dictionary<LambdaExpression, Delegate>? _serverReaders;
		private Dictionary<LambdaExpression, MultiSelectorPlan>? _multiSelectors;
		private Dictionary<Type, bool>? _isRecord;
		private string[] _shape = [];

		/// <summary>
		/// Discards the plans when the reader no longer has the column shape they were built for. A reader instance does
		/// not always mean one result set: <see cref="DbDataReader.NextResult"/> moves to a new shape, and providers such
		/// as Npgsql hand back the same reader object for every command on a connection.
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
			_recordPlans?.Clear();
			_scalarOrdinals?.Clear();
			_multiSelectors?.Clear();

			// Compiled projections are a function of the selector alone, not of the column shape.
		}

		/// <summary>Whether <paramref name="type"/> is a data record, looked up once per reader (a miss runs module constructors).</summary>
		public bool IsRecord(Type type)
		{
			_isRecord ??= [];
			if (!_isRecord.TryGetValue(type, out bool isRecord))
			{
				isRecord = DataRecords.TryGet(type, out _);
				_isRecord[type] = isRecord;
			}

			return isRecord;
		}

		/// <summary>The plan of a record over the columns <c>[start, end)</c> of this reader, built once per shape.</summary>
		public DataRecordPlan GetRecordPlan(DataRecordMetadata metadata, DbDataReader reader, int start, int end)
		{
			_recordPlans ??= [];
			if (!_recordPlans.TryGetValue((metadata, start, end), out DataRecordPlan? plan))
			{
				plan = DataRecordPlan.Create(metadata, reader, start, end);
				_recordPlans[(metadata, start, end)] = plan;
			}

			return plan;
		}

		/// <summary>The ordinal of a scalar projection's member: its column name when its owner is a record, else its name.</summary>
		public int GetScalarOrdinal(MemberExpression member, DbDataReader reader)
		{
			_scalarOrdinals ??= [];
			if (!_scalarOrdinals.TryGetValue(member.Member, out int ordinal))
			{
				ordinal = ScalarOrdinal(member, reader);
				_scalarOrdinals[member.Member] = ordinal;
			}

			return ordinal;
		}

		/// <summary>
		/// Returns the compiled projection for a single-parameter selector, or <see langword="null"/> when the selector is
		/// the identity and the materialised entity can be returned as-is.
		/// </summary>
		public Func<TData, TResult>? GetProjector<TData, TResult>(LambdaExpression selector)
		{
			_projectors ??= new(ReferenceEqualityComparer.Instance);
			if (!_projectors.TryGetValue(selector, out Delegate? projector))
			{
				projector = SelectorCompiler.Client<TData, TResult>(selector);
				_projectors[selector] = projector;
			}

			return (Func<TData, TResult>?)projector;
		}

		/// <summary>Returns the reader of a server projection to a type that is not a record.</summary>
		public Func<DbDataReader, TResult> GetServerReader<TResult>(LambdaExpression selector)
		{
			_serverReaders ??= new(ReferenceEqualityComparer.Instance);
			if (!_serverReaders.TryGetValue(selector, out Delegate? read))
			{
				read = SelectorCompiler.Server<TResult>(selector);
				_serverReaders[selector] = read;
			}

			return (Func<DbDataReader, TResult>)read;
		}

		public MultiSelectorPlan GetMultiSelectorPlan(LambdaExpression selector, DbDataReader reader, IReadOnlyList<int> layout)
		{
			_multiSelectors ??= new(ReferenceEqualityComparer.Instance);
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

			plan = new MultiSelectorPlan(SelectorCompiler.ClientMulti(selector), parameters);
			_multiSelectors[selector] = plan;
			return plan;
		}

		private ParameterPlan BuildParameterPlan(Type parameterType, DbDataReader reader, int start, int end)
		{
			bool windowed = end >= 0;
			end = windowed ? end : reader.FieldCount;

			if (ScalarTypes.IsScalar(parameterType))
			{
				return new ParameterPlan(metadata: null, plan: null, parameterType, missing: null, ordinal: start);
			}

			DataRecordMetadata metadata = DataRecords.Get(parameterType);

			// A parameter whose entity contributes no column to the result set is not present in the join at all; it
			// yields null, or the default for a value type.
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
	}
}
