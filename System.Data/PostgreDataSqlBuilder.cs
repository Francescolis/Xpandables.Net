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
/// The PostgreSQL builder: a <see cref="DataSqlBuilder"/> over <see cref="SqlDialectDefinition.PostgreSql"/>.
/// </summary>
/// <remarks>
/// To adjust the SQL it writes, derive from the dialect's definition and pass it to
/// <see cref="DataSqlBuilder(SqlDialectDefinition, DataSqlBuilderOptions?)"/>.
/// </remarks>
public sealed class PostgreDataSqlBuilder : DataSqlBuilder
{
	/// <summary>
	/// Initializes a new instance using <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public PostgreDataSqlBuilder()
		: this(null)
	{
	}

	/// <summary>
	/// Initializes a new instance with explicit translation options.
	/// </summary>
	/// <param name="options">The options governing translation. When <see langword="null"/>, defaults are used.</param>
	public PostgreDataSqlBuilder(DataSqlBuilderOptions? options)
		: base(SqlDialectDefinition.PostgreSql, options)
	{
	}
}
