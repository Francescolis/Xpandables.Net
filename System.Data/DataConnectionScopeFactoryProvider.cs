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
using Microsoft.Extensions.Options;

namespace System.Data;

/// <summary>
/// Provides a factory for creating database connection scopes, utilizing an underlying <see cref="IDataConnectionFactoryProvider"/>.
/// </summary>
/// <remarks>This class is sealed and cannot be inherited. It ensures that the provided factory provider is not
/// null and facilitates the creation of connection scopes based on the specified name and provider invariant
/// name.</remarks>
/// <param name="factoryProvider">The factory provider used to create database connection factories. This parameter cannot be null.</param>
/// <param name="scopeOptions">The scope options by connection name (<c>DataBuilder.UseConnectionStringName</c> configures
/// them), or <see langword="null"/> for the defaults.</param>
public sealed class DataConnectionScopeFactoryProvider(
	IDataConnectionFactoryProvider factoryProvider,
	IOptionsMonitor<DataConnectionScopeOptions>? scopeOptions = null) : IDataConnectionScopeFactoryProvider
{
	private readonly IDataConnectionFactoryProvider _factoryProvider = factoryProvider ?? throw new ArgumentNullException(nameof(factoryProvider));

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The database's <c>UseSqlDialect</c> definition writes another dialect than
	/// the connection's.</exception>
	public IDataConnectionScopeFactory GetScopeFactory(string name) =>
		Create(_factoryProvider.GetFactory(name), name);

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The database's <c>UseSqlDialect</c> definition writes another dialect than
	/// the connection's.</exception>
	public IDataConnectionScopeFactory GetScopeFactory(string name, string providerInvariantName) =>
		Create(_factoryProvider.GetFactory(name, providerInvariantName), name);

	// The database's own dialect definition (UseSqlDialect) runs the scopes of its named connection: their transient
	// failures, error codes and connection release follow it.
	private DataConnectionScopeFactory Create(IDataConnectionFactory factory, string name)
	{
		DataConnectionScopeOptions? options = scopeOptions?.Get(name);
		return new DataConnectionScopeFactory(factory, options?.Definition, options);
	}

	/// <inheritdoc />
	public Task<IDataConnectionScope> CreateScopeAsync(string name, CancellationToken cancellationToken = default) =>
		GetScopeFactory(name).CreateScopeAsync(cancellationToken);

	/// <inheritdoc />
	public Task<IDataConnectionScope> CreateScopeAsync(string name, string providerInvariantName, CancellationToken cancellationToken = default) =>
		GetScopeFactory(name, providerInvariantName).CreateScopeAsync(cancellationToken);

	/// <inheritdoc />
	public IDataConnectionScope CreateScope(string name) =>
		GetScopeFactory(name).CreateScope();

	/// <inheritdoc />
	public IDataConnectionScope CreateScope(string name, string providerInvariantName) =>
		GetScopeFactory(name, providerInvariantName).CreateScope();
}
