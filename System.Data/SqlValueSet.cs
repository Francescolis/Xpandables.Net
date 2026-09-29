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
namespace System.Data;

/// <summary>
/// The values a set-membership test (<c>Contains</c>, <see cref="SqlFunctions.In{T}"/>, <see cref="SqlFunctions.InTable{T}"/>,
/// <see cref="SqlFunctions.InArray{T}"/>) compares a column with, for <see cref="SqlDialectDefinition.WriteCollectionMembership"/>.
/// </summary>
public sealed class SqlValueSet
{
	private readonly Func<string, object?, SqlParameter> _createParameter;

	internal SqlValueSet(
		IReadOnlyList<object?> values,
		Type elementType,
		string? tableTypeName,
		bool requireProviderBinding,
		Func<string, object?, SqlParameter> createParameter)
	{
		Values = values;
		ElementType = elementType;
		TableTypeName = tableTypeName;
		RequireProviderBinding = requireProviderBinding;
		_createParameter = createParameter;
	}

	/// <summary>Gets the values: never empty, and never <see langword="null"/> (a null is tested with <c>IS NULL</c> by the builder).</summary>
	public IReadOnlyList<object?> Values { get; }

	/// <summary>Gets the CLR type of the column, without <see cref="Nullable{T}"/>.</summary>
	public Type ElementType { get; }

	/// <summary>Gets the SQL Server table type named by <see cref="SqlFunctions.InTable{T}"/>, or <see langword="null"/>.</summary>
	public string? TableTypeName { get; }

	/// <summary>
	/// Gets whether the query asked for a table-valued or array parameter (<see cref="SqlFunctions.InTable{T}"/>,
	/// <see cref="SqlFunctions.InArray{T}"/>): a dialect that cannot bind one throws instead of writing <c>IN</c> lists.
	/// </summary>
	public bool RequireProviderBinding { get; }

	/// <summary>
	/// Creates the parameter of one value, typed like the column (an enum on a text column is bound by name). A dialect that
	/// writes the set its own way creates each value's parameter here, inside <see cref="SqlWriter.WriteParameter"/>.
	/// </summary>
	/// <param name="name">The parameter name <see cref="SqlWriter.WriteParameter"/> gave.</param>
	/// <param name="value">One of <see cref="Values"/>.</param>
	/// <returns>The parameter.</returns>
	public SqlParameter CreateParameter(string name, object? value) => _createParameter(name, value);
}
