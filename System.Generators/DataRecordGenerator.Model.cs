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
		EquatableArray<DiagnosticInfo> Diagnostics)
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
		string DeclaringType);

	/// <summary>A public constructor that takes parameters.</summary>
	/// <param name="Parameters">The parameters, in order.</param>
	/// <param name="IsUnsafe">Whether the type has required members this constructor does not set: it is called through an unsafe accessor.</param>
	private sealed record ConstructorModel(EquatableArray<ParameterModel> Parameters, bool IsUnsafe);

	/// <summary>A constructor parameter.</summary>
	/// <param name="Name">The parameter name.</param>
	/// <param name="TypeName">The parameter type, fully qualified.</param>
	/// <param name="Column">The index of the column whose property is named like the parameter, or -1.</param>
	private sealed record ParameterModel(string Name, string TypeName, int Column);
}
