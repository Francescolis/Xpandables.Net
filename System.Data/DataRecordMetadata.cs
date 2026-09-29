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

namespace System.Data;

/// <summary>
/// What the library knows about a data record: its table, its columns and constructors, and the generated code that
/// reads a row into it and reads its values back. Instances are generated for the types marked
/// <see cref="DataRecordAttribute"/> and registered in <see cref="DataRecords"/>.
/// </summary>
public abstract class DataRecordMetadata
{
	private protected DataRecordMetadata(
		Type recordType,
		string table,
		string? schema,
		IReadOnlyList<DataColumnMetadata> columns,
		IReadOnlyList<DataConstructorMetadata> constructors,
		bool hasParameterlessConstructor)
	{
		ArgumentNullException.ThrowIfNull(recordType);
		ArgumentException.ThrowIfNullOrWhiteSpace(table);
		ArgumentNullException.ThrowIfNull(columns);
		ArgumentNullException.ThrowIfNull(constructors);

		RecordType = recordType;
		Table = table;
		Schema = schema;
		Columns = columns;
		Keys = [.. columns.Where(static column => column.IsKey)];
		Constructors = constructors;
		HasParameterlessConstructor = hasParameterlessConstructor;
	}

	/// <summary>The record type.</summary>
	public Type RecordType { get; }

	/// <summary>The table name: the <c>[Table]</c> name, else the type name.</summary>
	public string Table { get; }

	/// <summary>The schema from <c>[Table(Schema = …)]</c>, if any.</summary>
	public string? Schema { get; }

	/// <summary>The mapped properties, in declaration order.</summary>
	public IReadOnlyList<DataColumnMetadata> Columns { get; }

	/// <summary>The key columns, in column order.</summary>
	public IReadOnlyList<DataColumnMetadata> Keys { get; }

	/// <summary>The public constructors that take parameters.</summary>
	public IReadOnlyList<DataConstructorMetadata> Constructors { get; }

	/// <summary>Whether the type has a public parameterless constructor (always true for a struct).</summary>
	public bool HasParameterlessConstructor { get; }

	/// <summary>Reads the reader's current row into a new record.</summary>
	/// <param name="reader">The reader, positioned on a row.</param>
	/// <param name="plan">The plan built for this reader and this record type.</param>
	/// <returns>The record, boxed when it is a value type.</returns>
	public abstract object ReadObject(DbDataReader reader, DataRecordPlan plan);

	/// <summary>Returns the value of column <paramref name="column"/> (an index in <see cref="Columns"/>) of <paramref name="record"/>.</summary>
	/// <param name="record">The record.</param>
	/// <param name="column">The column index.</param>
	/// <returns>The value.</returns>
	public abstract object? GetValueObject(object record, int column);

	/// <summary>Increments the <c>[ConcurrencyCheck]</c> version columns of <paramref name="record"/>.</summary>
	/// <param name="record">The record.</param>
	public abstract void IncrementVersionObject(object record);

	/// <summary>
	/// Sets the database-generated column <paramref name="column"/> (an index in <see cref="Columns"/>) of
	/// <paramref name="record"/> from a value the database returned; any other column is left unchanged.
	/// </summary>
	/// <param name="record">The record.</param>
	/// <param name="column">The column index.</param>
	/// <param name="value">The database value, converted to the property type.</param>
	public abstract void SetValueObject(object record, int column, object? value);
}

/// <summary>The metadata of the data record <typeparamref name="T"/>. Generated; see <see cref="DataRecordMetadata"/>.</summary>
/// <typeparam name="T">The record type.</typeparam>
public abstract class DataRecordMetadata<T> : DataRecordMetadata
{
	/// <summary>Initializes the metadata.</summary>
	/// <param name="table">The table name.</param>
	/// <param name="schema">The schema, if any.</param>
	/// <param name="columns">The mapped properties, in declaration order.</param>
	/// <param name="constructors">The public constructors that take parameters.</param>
	/// <param name="hasParameterlessConstructor">Whether the type has a public parameterless constructor.</param>
	protected DataRecordMetadata(
		string table,
		string? schema,
		IReadOnlyList<DataColumnMetadata> columns,
		IReadOnlyList<DataConstructorMetadata> constructors,
		bool hasParameterlessConstructor)
		: base(typeof(T), table, schema, columns, constructors, hasParameterlessConstructor)
	{
	}

	/// <summary>Reads the reader's current row into a new record.</summary>
	/// <param name="reader">The reader, positioned on a row.</param>
	/// <param name="plan">The plan built for this reader and this record type.</param>
	/// <returns>The record.</returns>
	public abstract T Read(DbDataReader reader, DataRecordPlan plan);

	/// <summary>Returns the value of column <paramref name="column"/> (an index in <see cref="DataRecordMetadata.Columns"/>).</summary>
	/// <param name="record">The record.</param>
	/// <param name="column">The column index.</param>
	/// <returns>The value.</returns>
	public abstract object? GetValue(T record, int column);

	/// <summary>Increments the <c>[ConcurrencyCheck]</c> version columns of <paramref name="record"/>; does nothing without one.</summary>
	/// <param name="record">The record.</param>
	public abstract void IncrementVersion(T record);

	/// <summary>
	/// Sets the database-generated column <paramref name="column"/> (an index in <see cref="DataRecordMetadata.Columns"/>)
	/// of <paramref name="record"/> from a value the database returned; any other column is left unchanged.
	/// </summary>
	/// <param name="record">The record.</param>
	/// <param name="column">The column index.</param>
	/// <param name="value">The database value, converted to the property type.</param>
	public abstract void SetValue(T record, int column, object? value);

	/// <inheritdoc/>
	public sealed override object ReadObject(DbDataReader reader, DataRecordPlan plan) => Read(reader, plan)!;

	/// <inheritdoc/>
	public sealed override object? GetValueObject(object record, int column) => GetValue((T)record, column);

	/// <inheritdoc/>
	/// <exception cref="NotSupportedException"><typeparamref name="T"/> is a value type: the boxed copy would be incremented, not the caller's value.</exception>
	public sealed override void IncrementVersionObject(object record)
	{
		if (typeof(T).IsValueType)
		{
			throw new NotSupportedException($"'{typeof(T).Name}' is a value type: its version cannot be incremented through a boxed copy.");
		}

		IncrementVersion((T)record);
	}

	/// <inheritdoc/>
	/// <exception cref="NotSupportedException"><typeparamref name="T"/> is a value type: the boxed copy would be set, not the caller's value.</exception>
	public sealed override void SetValueObject(object record, int column, object? value)
	{
		if (typeof(T).IsValueType)
		{
			throw new NotSupportedException($"'{typeof(T).Name}' is a value type: its columns cannot be set through a boxed copy.");
		}

		SetValue((T)record, column, value);
	}
}
