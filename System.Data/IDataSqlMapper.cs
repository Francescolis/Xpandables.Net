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
	TResult MapToResult<TResult>(DbDataReader reader);

	/// <summary>
	/// Maps the first column of the current record to the scalar type <typeparamref name="TResult"/>.
	/// </summary>
	/// <remarks>
	/// The scalar counterpart of <see cref="MapToResult{TResult}(DbDataReader)"/>: it reads the first column only and
	/// converts it without a data record's metadata, so it serves any scalar type, trimmed or Native AOT alike.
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
	TResult MapToResult<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader)
		where TData : class;

	/// <summary>
	/// Maps the current row according to <paramref name="query"/>, reading each parameter of a client-evaluated
	/// selector over joined entities from the column range <paramref name="projectionLayout"/> gives it
	/// (<see cref="SqlQueryResult.ProjectionLayout"/>). The default implementation ignores the layout.
	/// </summary>
	/// <typeparam name="TData">The type of the data that the query operates on.</typeparam>
	/// <typeparam name="TResult">The type of the result produced by the mapping process.</typeparam>
	/// <param name="query">The data query that defines how to map the row.</param>
	/// <param name="reader">The data reader positioned on the row.</param>
	/// <param name="projectionLayout">The start ordinal of each selector parameter, or <see langword="null"/>.</param>
	/// <returns>The mapped result.</returns>
	TResult MapToResult<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		IReadOnlyList<int>? projectionLayout)
		where TData : class => MapToResult(query, reader);

	/// <summary>
	/// Returns the function that maps each row of <paramref name="reader"/>'s current result set according to
	/// <paramref name="query"/>, as <see cref="MapToResult{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader, IReadOnlyList{int})"/>
	/// maps one row. What depends on the result set alone (the columns, the plan of a record, a compiled projection) is
	/// resolved once, here; the repository asks for one per query it reads. The default implementation maps each row
	/// with <see cref="MapToResult{TData, TResult}(IDataQuery{TData, TResult}, DbDataReader, IReadOnlyList{int})"/>.
	/// </summary>
	/// <typeparam name="TData">The type of the data that the query operates on.</typeparam>
	/// <typeparam name="TResult">The type of the result produced by the mapping process.</typeparam>
	/// <param name="query">The data query that defines how to map the rows.</param>
	/// <param name="reader">The data reader whose current result set is mapped; it need not be positioned on a row.</param>
	/// <param name="projectionLayout">The start ordinal of each selector parameter, or <see langword="null"/>.</param>
	/// <returns>A function mapping the row the reader is positioned on; valid for the reader's current result set.</returns>
	Func<DbDataReader, TResult> CreateRowMapper<TData, TResult>(
		IDataQuery<TData, TResult> query,
		DbDataReader reader,
		IReadOnlyList<int>? projectionLayout)
		where TData : class => row => MapToResult(query, row, projectionLayout);

	/// <summary>
	/// Returns the function that maps each row of <paramref name="reader"/>'s current result set to
	/// <typeparamref name="TResult"/>, as <see cref="MapToResult{TResult}(DbDataReader)"/> maps one row, resolved once.
	/// The default implementation maps each row with <see cref="MapToResult{TResult}(DbDataReader)"/>.
	/// </summary>
	/// <typeparam name="TResult">The type of object to which each row is mapped.</typeparam>
	/// <param name="reader">The data reader whose current result set is mapped; it need not be positioned on a row.</param>
	/// <returns>A function mapping the row the reader is positioned on; valid for the reader's current result set.</returns>
	Func<DbDataReader, TResult> CreateRowMapper<TResult>(DbDataReader reader) => MapToResult<TResult>;
}
