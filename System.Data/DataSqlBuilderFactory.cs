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
public sealed class DataSqlBuilderFactory : IDataSqlBuilderFactory
{
	// Per instance, so that each sees its options; the factory is registered as a singleton, so each builder is still
	// created once per application. Indexed by SqlDialect.
	private readonly Lazy<IDataSqlBuilder>[] _builders;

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
		_builders =
		[
			new(() => new MsDataSqlBuilder(options)),
			new(() => new PostgreDataSqlBuilder(options)),
			new(() => new MyDataSqlBuilder(options)),
			new(() => new OracleDataSqlBuilder(options)),
			new(() => new LiteDataSqlBuilder(options)),
		];
	}

	/// <inheritdoc />
	public IDataSqlBuilder Create(SqlDialect dialect) =>
		(uint)dialect < (uint)_builders.Length
			? _builders[(int)dialect].Value
			: throw new ArgumentOutOfRangeException(nameof(dialect), dialect, $"Unsupported SQL dialect: {dialect}");

	/// <inheritdoc />
	public IDataSqlBuilder Create(string providerInvariantName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(providerInvariantName);

		return Create(DbProviders.GetDialect(providerInvariantName));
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
