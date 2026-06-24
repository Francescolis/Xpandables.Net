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
/// Creates instances of <see cref="IDataSqlServiceAccessor"/> using a configured SQL mapper and builder factory.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DataSqlServiceAccessorFactory"/> class.
/// </remarks>
/// <param name="sqlMapper">The SQL mapper.</param>
/// <param name="sqlBuilderFactory">The SQL builder factory.</param>
public sealed class DataSqlServiceAccessorFactory(IDataSqlMapper sqlMapper, IDataSqlBuilderFactory sqlBuilderFactory) : IDataSqlServiceAccessorFactory
{
	/// <summary>
	/// Creates an <see cref="IDataSqlServiceAccessor"/> for the specified provider invariant name.
	/// </summary>
	/// <param name="providerInvariantName">The provider invariant name.</param>
	/// <returns>An <see cref="IDataSqlServiceAccessor"/> instance.</returns>
	public IDataSqlServiceAccessor Create(string providerInvariantName)
	{
		ArgumentNullException.ThrowIfNull(providerInvariantName);
		IDataSqlBuilder sqlBuilder = sqlBuilderFactory.Create(providerInvariantName);
		return new DataSqlServiceAccessor(sqlBuilder, sqlMapper);
	}

	/// <summary>
	/// Creates an <see cref="IDataSqlServiceAccessor"/> for the specified SQL dialect.
	/// </summary>
	/// <param name="sqlDialect">The SQL dialect.</param>
	/// <returns>An <see cref="IDataSqlServiceAccessor"/> instance.</returns>
	public IDataSqlServiceAccessor Create(SqlDialect sqlDialect)
	{
		IDataSqlBuilder sqlBuilder = sqlBuilderFactory.Create(sqlDialect);
		return new DataSqlServiceAccessor(sqlBuilder, sqlMapper);
	}
}
