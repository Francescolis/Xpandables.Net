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

namespace System.Data;

/// <summary>
/// Defines a contract for mapping data from a database reader to a specified result type.
/// </summary>
/// <remarks>Implementations of this interface should provide the logic to convert data from the provided
/// DbDataReader into the desired TResult type. This is useful for data access layers that need to transform raw
/// database results into application-specific objects.</remarks>
public interface IDataSqlMapper
{
	/// <summary>
	/// Maps the current record from the specified <see cref="DbDataReader"/> to an instance of the specified type.
	/// </summary>
	/// <remarks>Ensure that the reader is positioned at a valid record before calling this method. The
	/// mapping assumes that the reader contains all required fields for the target type.</remarks>
	/// <typeparam name="TResult">The type of object to which the data from the reader will be mapped.</typeparam>
	/// <param name="reader">The <see cref="DbDataReader"/> containing the data to be mapped. The reader must be positioned at a valid record
	/// and not be closed.</param>
	/// <returns>An instance of <typeparamref name="TResult"/> populated with the data from the current record of the reader.</returns>
	[Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	TResult MapToResult<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(DbDataReader reader);

	/// <summary>
	/// Maps the first column of the current record to the scalar type <typeparamref name="TResult"/>.
	/// </summary>
	/// <remarks>
	/// This is the trim-safe and AOT-safe counterpart to <see cref="MapToResult{TResult}(DbDataReader)"/>. That
	/// method has to be annotated because the same signature also materialises entities, which requires reflection
	/// over constructors and properties — so a caller reading nothing but scalars would still inherit a warning it
	/// cannot act on. Scalar conversion needs no reflection at all, so it is exposed separately and carries no
	/// requirement.
	/// </remarks>
	/// <typeparam name="TResult">The scalar type to produce. Supported: strings, the numeric types, bool, char,
	/// <see cref="Guid"/>, enums, the date and time types, <see langword="byte"/> arrays, and their nullable forms.</typeparam>
	/// <param name="reader">The reader, positioned on a valid record.</param>
	/// <returns>The converted value, or the default of <typeparamref name="TResult"/> when the column is null.</returns>
	/// <exception cref="InvalidCastException">The column value cannot be converted to <typeparamref name="TResult"/>.</exception>
	TResult MapToScalar<TResult>(DbDataReader reader);

	/// <summary>
	/// Maps data from the specified data reader to a result of the given type according to the provided data query.
	/// </summary>
	/// <remarks>This method is typically used in data access scenarios to transform database records into
	/// domain-specific result types. The mapping behavior is determined by the provided query, allowing for
	/// flexible and reusable data transformations.</remarks>
	/// <typeparam name="TData">The type of the data that the query operates on. Must be a reference type.</typeparam>
	/// <typeparam name="TResult">The type of the result produced by the mapping process.</typeparam>
	/// <param name="query">The data query that defines how to map the data from the reader to the result type.</param>
	/// <param name="reader">The data reader that supplies the data to be mapped according to the query.</param>
	/// <returns>An instance of TResult representing the mapped result based on the data from the reader.</returns>
	[Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	TResult MapToResult<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class;

	/// <summary>
	/// Resolves, once for the result set of <paramref name="reader"/>, how each of its rows becomes a
	/// <typeparamref name="TResult"/> according to <paramref name="query"/>, and returns that mapping.
	/// </summary>
	/// <remarks>Call it after opening the reader and use the returned function for every row of the current result
	/// set: the per-row work is the materialisation alone. This default implementation, for mappers written before
	/// it existed, maps each row with <see cref="MapToResult{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader)"/>.</remarks>
	/// <typeparam name="TData">The type of the data that the query operates on.</typeparam>
	/// <typeparam name="TResult">The type of the result produced for each row.</typeparam>
	/// <param name="query">The data query that defines how to map the rows.</param>
	/// <param name="reader">The open reader, on the result set to map.</param>
	/// <returns>A function mapping the reader's current row.</returns>
	[Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	Func<DbDataReader, TResult> CreateMaterializer<TData, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class =>
		row => MapToResult(query, row);

	/// <summary>
	/// Resolves, once for the result set of <paramref name="reader"/>, how each of its rows becomes a
	/// <typeparamref name="TResult"/>, and returns that mapping.
	/// </summary>
	/// <remarks>The counterpart of <see cref="MapToResult{TResult}(DbDataReader)"/>, as
	/// <see cref="CreateMaterializer{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader)"/> is of the query
	/// overload.</remarks>
	/// <typeparam name="TResult">The type of the result produced for each row.</typeparam>
	/// <param name="reader">The open reader, on the result set to map.</param>
	/// <returns>A function mapping the reader's current row.</returns>
	[Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Materialising a row reads the result type's constructors and properties reflectively.")]
	Func<DbDataReader, TResult> CreateMaterializer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TResult>(
		DbDataReader reader) =>
		MapToResult<TResult>;
}
