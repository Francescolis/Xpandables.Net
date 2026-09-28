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
using Microsoft.Extensions.Primitives;

namespace System.Data;

/// <summary>
/// Provides a factory for creating database connection instances based on configuration settings.
/// </summary>
/// <remarks>This class manages a collection of database connection factories, allowing retrieval based on
/// connection string names and provider invariant names. It automatically clears the factory cache when the
/// configuration changes, ensuring that the latest settings are used.</remarks>
public sealed class DataConnectionFactoryProvider : IDataConnectionFactoryProvider, IDisposable
{
	private readonly IConfiguration _configuration;
	private readonly ConcurrentDictionary<string, Lazy<IDataConnectionFactory>> _factories;
	private readonly ConcurrentBag<Lazy<IDataConnectionFactory>> _built = [];
	private readonly IDisposable _reloadSubscription;

	/// <summary>
	/// Initializes a new instance of the <see cref="DataConnectionFactoryProvider"/> class.
	/// </summary>
	/// <param name="configuration">The application configuration.</param>
	public DataConnectionFactoryProvider(IConfiguration configuration)
	{
		_configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
		_factories = new ConcurrentDictionary<string, Lazy<IDataConnectionFactory>>(StringComparer.OrdinalIgnoreCase);

		_reloadSubscription = ChangeToken.OnChange(
			() => _configuration.GetReloadToken(),
			() => _factories.Clear());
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

		(string resolvedProvider, string providerConnectionString) = ResolveProvider(name, connectionString, null);
		string cacheKey = $"{name}|{resolvedProvider}";

		factory = Cached(cacheKey, () => new DataConnectionFactory(resolvedProvider, providerConnectionString));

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

		(string resolvedProvider, string providerConnectionString) = ResolveProvider(name, connectionString, providerInvariantName);
		string cacheKey = $"{name}|{resolvedProvider}";

		factory = Cached(cacheKey, () => new DataConnectionFactory(resolvedProvider, providerConnectionString));

		return true;
	}

	/// <inheritdoc />
	/// <remarks>
	/// Disposes every factory the provider built, and with it the <see cref="DbDataSource"/> — and connection pool — it
	/// owns. A reload of the configuration does not dispose them: factories handed out stay usable.
	/// </remarks>
	public void Dispose()
	{
		_reloadSubscription.Dispose();
		foreach (Lazy<IDataConnectionFactory> factory in _built)
		{
			if (factory.IsValueCreated && factory.Value is IDisposable disposable)
			{
				disposable.Dispose();
			}
		}
	}

	/// <summary>Builds a factory once per key, even when two callers ask at the same time.</summary>
	private IDataConnectionFactory Cached(string cacheKey, Func<IDataConnectionFactory> create)
	{
		Lazy<IDataConnectionFactory> factory = _factories.GetOrAdd(cacheKey, _ =>
		{
			var built = new Lazy<IDataConnectionFactory>(create, LazyThreadSafetyMode.ExecutionAndPublication);
			_built.Add(built);
			return built;
		});
		return factory.Value;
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
