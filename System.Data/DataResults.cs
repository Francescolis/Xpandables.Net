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
/// The rows of several queries read at once by
/// <see cref="IDataRepository{TData}.QueryAsync(CancellationToken, IDataQuery[])"/>, each read back by its query.
/// </summary>
public sealed class DataResults
{
	private readonly Dictionary<IDataQuery, object> _rows = new(ReferenceEqualityComparer.Instance);

	internal DataResults()
	{
	}

	internal void Add<TResult>(IDataQuery query, List<TResult> rows) => _rows.Add(query, rows);

	/// <summary>Gets the rows <paramref name="query"/> read.</summary>
	/// <typeparam name="TData">The query's data type.</typeparam>
	/// <typeparam name="TResult">The query's result type.</typeparam>
	/// <param name="query">One of the queries read (the same instance).</param>
	/// <returns>Its rows, in the order the query returned them.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
	/// <exception cref="ArgumentException"><paramref name="query"/> is not one of the queries read.</exception>
	public IReadOnlyList<TResult> Of<TData, TResult>(IDataQuery<TData, TResult> query)
		where TData : class
	{
		ArgumentNullException.ThrowIfNull(query);
		return _rows.TryGetValue(query, out object? rows)
			? (IReadOnlyList<TResult>)rows
			: throw new ArgumentException("The query is not one of the queries read.", nameof(query));
	}
}
