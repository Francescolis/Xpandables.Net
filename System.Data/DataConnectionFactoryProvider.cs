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
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Microsoft.Extensions.Configuration;

namespace System.Data;

/// <summary>
/// Provides a factory for creating database connection instances based on configuration settings.
/// </summary>
/// <remarks>This class manages a collection of database connection factories, allowing retrieval based on
/// connection string names and provider invariant names. Each request reads the connection string from the
/// configuration: a factory is built once per provider and connection string, so a reload that changes a string gets a
/// new factory, and one that changes nothing keeps the factory and its connection pool.</remarks>
public sealed class DataConnectionFactoryProvider : IDataConnectionFactoryProvider, IDisposable
{
	private readonly IConfiguration _configuration;
	private readonly ConcurrentDictionary<(string Provider, string ConnectionString), Lazy<IDataConnectionFactory>> _factories = new();

	/// <summary>
	/// Initializes a new instance of the <see cref="DataConnectionFactoryProvider"/> class.
	/// </summary>
	/// <param name="configuration">The application configuration.</param>
	public DataConnectionFactoryProvider(IConfiguration configuration) =>
		_configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

	/// <inheritdoc />
	public IDataConnectionFactory GetFactory(string name) => Find(name, null);

	/// <inheritdoc />
	public IDataConnectionFactory GetFactory(string name, string providerInvariantName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(providerInvariantName);
		return Find(name, providerInvariantName);
	}

	/// <inheritdoc />
	public bool TryGetFactory(string name, [NotNullWhen(true)] out IDataConnectionFactory? factory) =>
		TryFind(name, null, out factory);

	/// <inheritdoc />
	public bool TryGetFactory(string name, string providerInvariantName, [NotNullWhen(true)] out IDataConnectionFactory? factory) =>
		TryFind(name, providerInvariantName, out factory);

	/// <inheritdoc />
	/// <remarks>
	/// Disposes every factory the provider built, and with it the <see cref="DbDataSource"/> — and connection pool — it
	/// owns. A reload of the configuration does not dispose them: factories handed out stay usable.
	/// </remarks>
	public void Dispose()
	{
		foreach (Lazy<IDataConnectionFactory> factory in _factories.Values)
		{
			if (factory.IsValueCreated && factory.Value is IDisposable disposable)
			{
				disposable.Dispose();
			}
		}
	}

	private IDataConnectionFactory Find(string name, string? providerInvariantName) =>
		TryFind(name, providerInvariantName, out IDataConnectionFactory? factory)
			? factory
			: throw new InvalidOperationException($"No connection string named '{name}' was found.");

	private bool TryFind(string name, string? providerInvariantName, [NotNullWhen(true)] out IDataConnectionFactory? factory)
	{
		ArgumentNullException.ThrowIfNull(name);

		string? connectionString = _configuration.GetConnectionString(name);
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			factory = null;
			return false;
		}

		// Built once per key, even when two callers ask at the same time: only the Lazy that GetOrAdd keeps is created.
		(string Provider, string ConnectionString) key = ResolveProvider(name, connectionString, providerInvariantName);
		factory = _factories.GetOrAdd(key, static resolved => new Lazy<IDataConnectionFactory>(
			() => new DataConnectionFactory(resolved.Provider, resolved.ConnectionString), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
		return true;
	}

	/// <summary>
	/// Resolves the provider of a connection string: the explicit invariant name, else its <c>Provider=</c> keyword.
	/// The keyword is removed from the string handed to the provider, which does not know it.
	/// </summary>
	private static (string Provider, string ConnectionString) ResolveProvider(string name, string connectionString, string? providerInvariantName)
	{
		var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
		string? keyword = builder.TryGetValue("Provider", out object? value)
			? Convert.ToString(value, CultureInfo.InvariantCulture)
			: null;

		string provider = !string.IsNullOrWhiteSpace(providerInvariantName) ? providerInvariantName
			: !string.IsNullOrWhiteSpace(keyword) ? keyword
			: throw new InvalidOperationException(
				$"The connection string '{name}' names no provider. Add 'Provider=<invariant name>' to it " +
				"(for example Provider=Microsoft.Data.SqlClient) or pass the provider invariant name.");

		if (keyword is null)
		{
			return (provider, connectionString);
		}

		_ = builder.Remove("Provider");
		return (provider, builder.ConnectionString);
	}
}
