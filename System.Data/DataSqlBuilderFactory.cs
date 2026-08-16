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

using System.Diagnostics.CodeAnalysis;

namespace System.Data;

/// <summary>
/// Provides a default implementation of <see cref="IDataSqlBuilderFactory"/> that creates 
/// SQL builders for different database dialects.
/// </summary>
[RequiresDynamicCode("SQL builders require dynamic code generation for expression compilation.")]
public sealed class DataSqlBuilderFactory : IDataSqlBuilderFactory
{
	// Instance rather than static: a static Lazy built from a parameterless `new` is process-global and
	// could never see configured options. The factory itself is registered as a singleton, so builders
	// are still created once per application.
	private readonly Lazy<MsDataSqlBuilder> _sqlServerBuilder;
	private readonly Lazy<PostgreDataSqlBuilder> _postgreSqlBuilder;
	private readonly Lazy<MyDataSqlBuilder> _mySqlBuilder;
	private readonly Lazy<OracleDataSqlBuilder> _oracleBuilder;
	private readonly Lazy<LiteDataSqlBuilder> _liteSqlBuilder;

	/// <summary>
	/// Initializes a new instance whose builders use <see cref="DataSqlBuilderOptions"/> defaults.
	/// </summary>
	public DataSqlBuilderFactory()
		: this(null)
	{
	}

	/// <summary>
	/// Initializes a new instance whose builders use the supplied translation options.
	/// </summary>
	/// <param name="options">The options handed to every builder this factory creates.
	/// When <see langword="null"/>, defaults are used.</param>
	public DataSqlBuilderFactory(DataSqlBuilderOptions? options)
	{
		_sqlServerBuilder = new(() => new MsDataSqlBuilder(options));
		_postgreSqlBuilder = new(() => new PostgreDataSqlBuilder(options));
		_mySqlBuilder = new(() => new MyDataSqlBuilder(options));
		_oracleBuilder = new(() => new OracleDataSqlBuilder(options));
		_liteSqlBuilder = new(() => new LiteDataSqlBuilder(options));
	}

	/// <inheritdoc />
	public IDataSqlBuilder Create(SqlDialect dialect)
	{
		return dialect switch
		{
			SqlDialect.SqlServer => _sqlServerBuilder.Value,
			SqlDialect.PostgreSql => _postgreSqlBuilder.Value,
			SqlDialect.MySql => _mySqlBuilder.Value,
			SqlDialect.Oracle => _oracleBuilder.Value,
			SqlDialect.SQLite => _liteSqlBuilder.Value,
			_ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, $"Unsupported SQL dialect: {dialect}")
		};
	}

	/// <inheritdoc />
	public IDataSqlBuilder Create(string providerInvariantName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(providerInvariantName);

		SqlDialect dialect = GetDialectFromProvider(providerInvariantName);
		return Create(dialect);
	}

	/// <summary>
	/// Gets the SQL dialect for a provider invariant name.
	/// </summary>
	/// <param name="providerInvariantName">The provider invariant name.</param>
	/// <returns>The corresponding SQL dialect.</returns>
	/// <exception cref="ArgumentException">Thrown when the provider is not recognized.</exception>
	public static SqlDialect GetDialectFromProvider(string providerInvariantName) =>
		DbProviders.GetDialect(providerInvariantName);
}
