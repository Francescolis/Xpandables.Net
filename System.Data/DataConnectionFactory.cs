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
using System.Data.Common;

namespace System.Data;

/// <summary>
/// Provides a default implementation of <see cref="IDataConnectionFactory"/> that creates 
/// database connections using <see cref="DbProviderFactories"/>.
/// </summary>
/// <remarks>
/// <para>This factory uses the registered <see cref="DbProviderFactory"/> to create connections.
/// Ensure the provider is registered before using this factory by calling
/// <c>DbProviderFactories.RegisterFactory</c>.</para>
/// <para>Its <see cref="DataSource"/> is the provider's (<see cref="DbProviderFactory.CreateDataSource(string)"/>),
/// created on first use and disposed with the factory.</para>
/// </remarks>
/// <param name="providerInvariantName">The invariant name of the database provider
/// (e.g., <see cref="DbProviders.MsSqlServer.InvariantName"/>).</param>
/// <param name="connectionString">The connection string to use when creating connections.</param>
/// <param name="dialect">The SQL dialect the provider speaks.</param>
/// <exception cref="ArgumentException">
/// Thrown when <paramref name="providerInvariantName"/> or <paramref name="connectionString"/> is null or empty.
/// </exception>
public sealed class DataConnectionFactory(string providerInvariantName, string connectionString, SqlDialect dialect)
	: IDataConnectionFactory, IDisposable, IAsyncDisposable
{
	private readonly DbProviderFactory _providerFactory = DbProviders.GetFactory(providerInvariantName);
	private readonly Lock _dataSourceLock = new();
	private DbDataSource? _dataSource;
	private int _disposed;

	/// <summary>
	/// Initializes a factory whose dialect is inferred from <paramref name="providerInvariantName"/>.
	/// </summary>
	/// <param name="providerInvariantName">The invariant name of the database provider.</param>
	/// <param name="connectionString">The connection string to use when creating connections.</param>
	/// <exception cref="ArgumentException">
	/// Thrown when either argument is null or empty, or when the provider is not one this library can map
	/// to a dialect. Inference previously fell back to <see cref="SqlDialect.SqlServer"/> for anything
	/// unrecognised, so a typo in the provider name produced T-SQL against whatever engine was actually
	/// connected — a failure that surfaces far from its cause. Use the overload that takes an explicit
	/// <see cref="SqlDialect"/> for a custom provider.
	/// </exception>
	public DataConnectionFactory(string providerInvariantName, string connectionString)
		: this(providerInvariantName, connectionString, ResolveDialect(providerInvariantName))
	{
	}

	private static SqlDialect ResolveDialect(string providerInvariantName)
	{
		// Report an unregistered provider before an unmappable one: registration is the more common
		// and more actionable mistake, and reporting it second would mask it.
		_ = DbProviders.GetFactory(providerInvariantName);
		return DbProviders.GetDialect(providerInvariantName);
	}

	/// <inheritdoc />
	public string ProviderInvariantName { get; } = !string.IsNullOrWhiteSpace(providerInvariantName)
		? providerInvariantName
		: throw new ArgumentException("Provider invariant name cannot be null or empty.", nameof(providerInvariantName));

	/// <inheritdoc />
	public string ConnectionString { get; } = !string.IsNullOrWhiteSpace(connectionString)
		? connectionString
		: throw new ArgumentException("Connection string cannot be null or empty.", nameof(connectionString));

	/// <inheritdoc />
	public SqlDialect Dialect { get; } = dialect;

	/// <inheritdoc />
	/// <exception cref="ObjectDisposedException">Thrown when the factory has been disposed.</exception>
	public DbDataSource DataSource
	{
		get
		{
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

			if (Volatile.Read(ref _dataSource) is { } dataSource)
			{
				return dataSource;
			}

			// Under a lock: a provider data source owns a connection pool, and a second one created by a racing
			// caller would never be disposed.
			lock (_dataSourceLock)
			{
				return _dataSource ??= _providerFactory.CreateDataSource(ConnectionString);
			}
		}
	}

	/// <summary>Disposes the data source, closing the connections of its pool.</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 0)
		{
			TakeDataSource()?.Dispose();
		}
	}

	/// <summary>Disposes the data source, closing the connections of its pool.</summary>
	/// <returns>A task that completes when the data source is disposed.</returns>
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 0 && TakeDataSource() is { } dataSource)
		{
			await dataSource.DisposeAsync().ConfigureAwait(false);
		}
	}

	private DbDataSource? TakeDataSource()
	{
		lock (_dataSourceLock)
		{
			DbDataSource? dataSource = _dataSource;
			_dataSource = null;
			return dataSource;
		}
	}

	/// <inheritdoc />
	public DbConnection CreateConnection()
	{
		DbConnection connection = _providerFactory.CreateConnection()
			?? throw new InvalidOperationException(
				$"The provider '{ProviderInvariantName}' returned a null connection. " +
				$"Ensure the provider factory is correctly implemented.");

		connection.ConnectionString = ConnectionString;
		return connection;
	}

	/// <inheritdoc />
	public async Task<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default)
	{
		DbConnection connection = CreateConnection();

		try
		{
			await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
			return connection;
		}
		catch
		{
			await connection.DisposeAsync().ConfigureAwait(false);
			throw;
		}
	}

	/// <inheritdoc />
	public DbConnection CreateOpenConnection()
	{
		DbConnection connection = CreateConnection();

		try
		{
			connection.Open();
			return connection;
		}
		catch
		{
			connection.Dispose();
			throw;
		}
	}
}
