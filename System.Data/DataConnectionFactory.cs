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
/// Provides the default <see cref="IDataConnectionFactory"/>: connections come from a <see cref="DbDataSource"/>.
/// </summary>
/// <remarks>
/// <para>Give it a data source you built — for example an <c>NpgsqlDataSource</c> with its pooling and type mapping —
/// and it borrows it; give it a provider invariant name and a connection string and it builds one with
/// <see cref="DbProviderFactory.CreateDataSource(string)"/> and owns it. Register the provider first with
/// <c>DbProviderFactories.RegisterFactory</c>.</para>
/// <para>Disposing the factory disposes a data source it built, never one it was given.</para>
/// </remarks>
public sealed class DataConnectionFactory : IDataConnectionFactory, IDisposable, IAsyncDisposable
{
	private readonly bool _ownsDataSource;

	/// <summary>
	/// Initializes a factory over a data source the caller owns.
	/// </summary>
	/// <param name="dataSource">The data source that creates the connections. It is not disposed by the factory.</param>
	/// <param name="dialect">The SQL dialect the data source's provider speaks.</param>
	/// <exception cref="ArgumentNullException"><paramref name="dataSource"/> is null.</exception>
	public DataConnectionFactory(DbDataSource dataSource, SqlDialect dialect)
	{
		DataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
		Dialect = dialect;
		ProviderInvariantName = dialect switch
		{
			SqlDialect.SqlServer => DbProviders.MsSqlServer.InvariantName,
			SqlDialect.PostgreSql => DbProviders.PostgreSql.InvariantName,
			SqlDialect.MySql => DbProviders.MySql.InvariantName,
			SqlDialect.Oracle => DbProviders.Oracle.InvariantName,
			SqlDialect.SQLite => DbProviders.SQLite.InvariantName,
			_ => dialect.ToString()
		};
	}

	/// <summary>
	/// Initializes a factory that builds, and owns, a data source for a registered provider.
	/// </summary>
	/// <param name="providerInvariantName">The invariant name of the registered provider
	/// (e.g., <see cref="DbProviders.MsSqlServer.InvariantName"/>).</param>
	/// <param name="connectionString">The connection string.</param>
	/// <param name="dialect">The SQL dialect the provider speaks.</param>
	/// <exception cref="ArgumentException">
	/// <paramref name="providerInvariantName"/> or <paramref name="connectionString"/> is null or empty.
	/// </exception>
	public DataConnectionFactory(string providerInvariantName, string connectionString, SqlDialect dialect)
	{
		// ArgumentException for null too, as before: ThrowIfNullOrWhiteSpace would throw ArgumentNullException.
		if (string.IsNullOrWhiteSpace(providerInvariantName))
		{
			throw new ArgumentException("Provider invariant name cannot be null or empty.", nameof(providerInvariantName));
		}

		if (string.IsNullOrWhiteSpace(connectionString))
		{
			throw new ArgumentException("Connection string cannot be null or empty.", nameof(connectionString));
		}

		ProviderInvariantName = providerInvariantName;
		Dialect = dialect;
		DataSource = DbProviders.GetFactory(providerInvariantName).CreateDataSource(connectionString);
		_ownsDataSource = true;
	}

	/// <summary>
	/// Initializes a factory that builds, and owns, a data source for a registered provider whose dialect is inferred
	/// from its invariant name.
	/// </summary>
	/// <param name="providerInvariantName">The invariant name of the registered provider.</param>
	/// <param name="connectionString">The connection string.</param>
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

	/// <summary>
	/// Gets the data source the connections come from.
	/// </summary>
	public DbDataSource DataSource { get; }

	/// <inheritdoc />
	public string ProviderInvariantName { get; }

	/// <inheritdoc />
	/// <remarks>The data source's connection string. It may differ from the configured one: a provider can normalise it
	/// (Npgsql drops the password once a connection has opened).</remarks>
	public string ConnectionString => DataSource.ConnectionString;

	/// <inheritdoc />
	public SqlDialect Dialect { get; }

	/// <inheritdoc />
	public DbConnection CreateConnection() => DataSource.CreateConnection();

	/// <inheritdoc />
	public async Task<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default) =>
		await DataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

	/// <inheritdoc />
	public DbConnection CreateOpenConnection() => DataSource.OpenConnection();

	/// <inheritdoc />
	public void Dispose()
	{
		if (_ownsDataSource)
		{
			DataSource.Dispose();
		}
	}

	/// <inheritdoc />
	public ValueTask DisposeAsync() => _ownsDataSource ? DataSource.DisposeAsync() : ValueTask.CompletedTask;
}
