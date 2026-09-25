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
/// connection string names and provider invariant names. The connection string is read from the configuration on
/// every call, and factories are cached by provider and connection string: a changed connection string gets a new
/// factory, an unchanged one keeps its factory — and the connection pool of its <see cref="DbDataSource"/> — across
/// configuration reloads. Disposing the provider disposes the factories, and so their data sources.</remarks>
public sealed class DataConnectionFactoryProvider : IDataConnectionFactoryProvider, IDisposable
{
	private readonly IConfiguration _configuration;
	private readonly ConcurrentDictionary<string, DataConnectionFactory> _factories;

	/// <summary>
	/// Initializes a new instance of the <see cref="DataConnectionFactoryProvider"/> class.
	/// </summary>
	/// <param name="configuration">The application configuration.</param>
	public DataConnectionFactoryProvider(IConfiguration configuration)
	{
		_configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
		// Ordinal: two connection strings differing only in case (a password, a file name on Linux) are two
		// databases, and must not share a factory.
		_factories = new ConcurrentDictionary<string, DataConnectionFactory>(StringComparer.Ordinal);
	}

	/// <inheritdoc />
	public IDataConnectionFactory GetFactory(string name)
	{
		ArgumentNullException.ThrowIfNull(name);
		if (TryGetFactory(name, out IDataConnectionFactory? factory))
		{
			return factory;
		}

		throw new InvalidOperationException($"No connection string named '{name}' was found.");
	}

	/// <inheritdoc />
	public IDataConnectionFactory GetFactory(string name, string providerInvariantName)
	{
		ArgumentNullException.ThrowIfNull(name);
		ArgumentException.ThrowIfNullOrWhiteSpace(providerInvariantName);

		if (!TryGetFactory(name, providerInvariantName, out IDataConnectionFactory? factory))
		{
			throw new InvalidOperationException($"No connection string named '{name}' was found.");
		}

		return factory;
	}

	/// <inheritdoc />
	public bool TryGetFactory(string name, [NotNullWhen(true)] out IDataConnectionFactory? factory)
	{
		ArgumentNullException.ThrowIfNull(name);

		string? connectionString = _configuration.GetConnectionString(name);
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			factory = null;
			return false;
		}

		string resolvedProvider = ResolveProviderInvariantName(connectionString, null);
		// Keyed by what the factory is built from: a connection string changed without a reload notification
		// (or read by a caller racing the reload) can no longer be answered with the factory of the old one.
		string cacheKey = $"{resolvedProvider}|{connectionString}";

		factory = _factories.GetOrAdd(cacheKey,
			_ => new DataConnectionFactory(resolvedProvider, connectionString));

		return true;
	}

	/// <inheritdoc />
	public bool TryGetFactory(string name, string providerInvariantName, [NotNullWhen(true)] out IDataConnectionFactory? factory)
	{
		ArgumentNullException.ThrowIfNull(name);

		string? connectionString = _configuration.GetConnectionString(name);
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			factory = null;
			return false;
		}

		string resolvedProvider = ResolveProviderInvariantName(connectionString, providerInvariantName);
		// Keyed by what the factory is built from: a connection string changed without a reload notification
		// (or read by a caller racing the reload) can no longer be answered with the factory of the old one.
		string cacheKey = $"{resolvedProvider}|{connectionString}";

		factory = _factories.GetOrAdd(cacheKey,
			_ => new DataConnectionFactory(resolvedProvider, connectionString));

		return true;
	}

	/// <inheritdoc />
	// ponytail: the factory of a connection string that a reload replaced stays cached, and its data source alive,
	// until the provider is disposed — scopes created before the reload may still lease from it. Bounded by the
	// number of distinct connection strings the application ever reads; evict with reference counting if that grows.
	public void Dispose()
	{
		foreach (DataConnectionFactory factory in _factories.Values)
		{
			factory.Dispose();
		}

		_factories.Clear();
	}

	private static string ResolveProviderInvariantName(string connectionString, string? providerInvariantName)
	{
		if (!string.IsNullOrWhiteSpace(providerInvariantName))
		{
			return providerInvariantName;
		}

		try
		{
			var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
			if (builder.TryGetValue("Provider", out object? provider))
			{
				string? value = Convert.ToString(provider, CultureInfo.InvariantCulture);
				if (!string.IsNullOrWhiteSpace(value))
				{
					return value;
				}
			}
		}
		catch (ArgumentException)
		{
			// Reported below: a connection string that cannot be parsed names no provider either.
		}

		// No silent SQL Server default: a PostgreSQL connection string without a Provider key used to get the
		// SqlClient factory and fail much later with an unrelated error ("Keyword not supported: 'host'").
		throw new InvalidOperationException(
			"The connection string names no provider. Add a 'Provider=<invariant name>' entry to it " +
			$"(for example Provider={DbProviders.PostgreSql.InvariantName}), or pass the provider invariant name explicitly.");
	}
}
