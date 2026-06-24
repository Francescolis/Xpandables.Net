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
/// Provides access to the SQL builder and mapper services for data operations.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DataSqlServiceAccessor"/> class.
/// </remarks>
/// <param name="dataSqlBuilder">The SQL builder.</param>
/// <param name="dataSqlMapper">The data SQL mapper.</param>
public sealed class DataSqlServiceAccessor(IDataSqlBuilder dataSqlBuilder, IDataSqlMapper dataSqlMapper) : IDataSqlServiceAccessor
{
	/// <summary>
	/// Gets the SQL builder.
	/// </summary>
	public IDataSqlBuilder DataSqlBuilder { get; } = dataSqlBuilder ?? throw new ArgumentNullException(nameof(dataSqlBuilder));

	/// <summary>
	/// Gets the data SQL mapper.
	/// </summary>
	public IDataSqlMapper DataSqlMapper { get; } = dataSqlMapper ?? throw new ArgumentNullException(nameof(dataSqlMapper));
}
