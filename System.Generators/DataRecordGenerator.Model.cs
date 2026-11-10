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
using System.Generators;

namespace System.Data;

public sealed partial class DataRecordGenerator
{
	/// <summary>How the generated reader assigns a property.</summary>
	private enum SetterKind
	{
		/// <summary>No setter: the reader never assigns the property.</summary>
		None,

		/// <summary>An accessible <c>set</c> accessor: a plain assignment.</summary>
		Direct,

		/// <summary>An <c>init</c> or inaccessible setter: an <c>UnsafeAccessor</c> to the setter method.</summary>
		UnsafeAccessor,
	}

	/// <summary>One data record: everything the emitter writes, and the diagnostics that stop it.</summary>
	private sealed record RecordModel(
		string FullyQualifiedName,
		string HintName,
		string SafeName,
		bool IsValueType,
		string Table,
		string? Schema,
		EquatableArray<ColumnModel> Columns,
		EquatableArray<ConstructorModel> Constructors,
		bool HasParameterlessConstructor,
		bool ParameterlessIsUnsafe,
		EquatableArray<DiagnosticInfo> Diagnostics,
		EquatableArray<string> SuppressedIds = default)
	{
		public bool HasErrors => Diagnostics.Items.Any(static d => d.Descriptor.DefaultSeverity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
	}

	/// <summary>A mapped property.</summary>
	/// <param name="PropertyName">The property name.</param>
	/// <param name="ColumnName">The column name.</param>
	/// <param name="TypeName">The property type, fully qualified.</param>
	/// <param name="SqlTypeName">The <c>[Column]</c> type name, if any.</param>
	/// <param name="IsNullable">Whether the column can hold NULL.</param>
	/// <param name="IsKey">Whether the column is part of the key.</param>
	/// <param name="Generation">The <c>DataColumnGeneration</c> member name.</param>
	/// <param name="IsConcurrencyToken">Whether updates and deletes compare the column.</param>
	/// <param name="IsVersion">Whether the column is a <c>[ConcurrencyCheck]</c> version number the repository increments.</param>
	/// <param name="Setter">How the reader assigns the property.</param>
	/// <param name="DeclaringType">The type that declares the property, fully qualified (the target of an unsafe accessor).</param>
	/// <param name="Value">The data value the property holds, or <see langword="null"/> for a scalar property.</param>
	/// <param name="IsUnicode">False for a property marked <c>[Unicode(false)]</c>.</param>
	private sealed record ColumnModel(
		string PropertyName,
		string ColumnName,
		string TypeName,
		string? SqlTypeName,
		bool IsNullable,
		bool IsKey,
		string Generation,
		bool IsConcurrencyToken,
		bool IsVersion,
		SetterKind Setter,
		string DeclaringType,
		ValueColumnModel? Value = null,
		bool IsUnicode = true)
	{
		/// <summary>The CLR type of the column: the property type, or the primitive of a data value.</summary>
		public string ColumnTypeName => Value?.ColumnTypeName ?? TypeName;
	}

	/// <summary>A property or constructor parameter holding a data value (<c>[DataValue]</c>), stored as its primitive.</summary>
	/// <param name="ValueTypeName">The data value type, fully qualified, without <c>?</c>.</param>
	/// <param name="PrimitiveTypeName">The primitive type, fully qualified.</param>
	/// <param name="ColumnTypeName">The column type: the primitive, made nullable for a <c>Nullable&lt;T&gt;</c> property.</param>
	/// <param name="WrapFormat">The expression creating a value, with <c>{0}</c> for the primitive.</param>
	/// <param name="ValueProperty">The property holding the primitive.</param>
	/// <param name="IsReference">Whether the data value is a class.</param>
	/// <param name="IsNullableStruct">Whether the property is a <c>Nullable&lt;T&gt;</c> of the data value.</param>
	/// <param name="RegisterHere">Whether this assembly registers the value: only a referenced assembly declares it, with <c>[assembly: DataValue]</c>.</param>
	private sealed record ValueColumnModel(
		string ValueTypeName,
		string PrimitiveTypeName,
		string ColumnTypeName,
		string WrapFormat,
		string ValueProperty,
		bool IsReference,
		bool IsNullableStruct,
		bool RegisterHere = false);

	/// <summary>A public constructor that takes parameters.</summary>
	/// <param name="Parameters">The parameters, in order.</param>
	/// <param name="IsUnsafe">Whether the type has required members this constructor does not set: it is called through an unsafe accessor.</param>
	private sealed record ConstructorModel(EquatableArray<ParameterModel> Parameters, bool IsUnsafe);

	/// <summary>A constructor parameter.</summary>
	/// <param name="Name">The parameter name.</param>
	/// <param name="TypeName">The parameter type, fully qualified.</param>
	/// <param name="Column">The index of the column whose property is named like the parameter, or -1.</param>
	/// <param name="Value">The data value the parameter takes, or <see langword="null"/>.</param>
	private sealed record ParameterModel(string Name, string TypeName, int Column, ValueColumnModel? Value);
}
