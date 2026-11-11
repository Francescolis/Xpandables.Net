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
/// Provides a default implementation of <see cref="IDataConnectionScopeFactory"/> that creates 
/// <see cref="DataConnectionScope"/> instances using an <see cref="IDataConnectionFactory"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CreateScope"/> and <see cref="CreateScopeAsync"/> create a scope with a <strong>closed</strong>
/// connection that opens lazily on first use via <see cref="IDataConnectionScope.EnsureOpenAsync"/>,
/// avoiding synchronous thread-pool blocking during connection establishment.
/// <see cref="CreateOpenScope"/> and <see cref="CreateOpenScopeAsync"/> open the connection eagerly.
/// </para>
/// </remarks>
/// <param name="connectionFactory">The factory used to create database connections.</param>
/// <param name="definition">The application's dialect definition (<c>DataBuilder.UseSqlDialect</c>), or <see langword="null"/> for the built-in one; its dialect is the connection's.</param>
/// <param name="options">How the scopes created run their commands, or <see langword="null"/> for the defaults.</param>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="connectionFactory"/> is null.</exception>
/// <exception cref="InvalidOperationException">Thrown when <paramref name="definition"/> writes another dialect than the
/// connection's.</exception>
public sealed class DataConnectionScopeFactory(
	IDataConnectionFactory connectionFactory,
	SqlDialectDefinition? definition = null,
	DataConnectionScopeOptions? options = null)
	: IDataConnectionScopeFactory
{
	private readonly IDataConnectionFactory _connectionFactory = connectionFactory
		?? throw new ArgumentNullException(nameof(connectionFactory));

	// A custom definition (DataBuilder.UseSqlDialect) reaches the scope too: its savepoint name limit applies.
	private readonly SqlDialectDefinition? _definition =
		definition is null || definition.Dialect == connectionFactory.Dialect
			? definition
			: throw new InvalidOperationException(
				$"The SQL dialect definition '{definition.GetType().Name}' writes {definition.Dialect}, but the database is {connectionFactory.Dialect}.");

	private DataConnectionScope Scope(DbConnection connection) =>
		_definition is null
			? new DataConnectionScope(connection, _connectionFactory.Dialect, options)
			: new DataConnectionScope(connection, _definition, options);

	/// <inheritdoc />
	public async Task<IDataConnectionScope> CreateScopeAsync(CancellationToken cancellationToken = default)
	{
		DbConnection connection = await _connectionFactory
			.CreateConnectionAsync(cancellationToken)
			.ConfigureAwait(false);

		return Scope(connection);
	}

	/// <inheritdoc/>
	/// <remarks>The scope opens the connection: it is the scope's to give back (<see cref="DataConnectionRelease"/>).</remarks>
	public async Task<IDataConnectionScope> CreateOpenScopeAsync(CancellationToken cancellationToken = default)
	{
		IDataConnectionScope scope = await CreateScopeAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			await scope.EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
			return scope;
		}
		catch
		{
			await scope.DisposeAsync().ConfigureAwait(false);
			throw;
		}
	}

	/// <inheritdoc />
	/// <remarks>
	/// Creates a scope with a closed connection. The connection will be opened
	/// asynchronously on first use via <see cref="IDataConnectionScope.EnsureOpenAsync"/>.
	/// This avoids blocking a thread-pool thread during connection establishment.
	/// </remarks>
	public IDataConnectionScope CreateScope()
	{
		DbConnection connection = _connectionFactory.CreateConnection();
		return Scope(connection);
	}

	/// <inheritdoc />
	/// <remarks>The scope opens the connection: it is the scope's to give back (<see cref="DataConnectionRelease"/>).</remarks>
	public IDataConnectionScope CreateOpenScope()
	{
		IDataConnectionScope scope = CreateScope();
		try
		{
			scope.EnsureOpen();
			return scope;
		}
		catch
		{
			scope.Dispose();
			throw;
		}
	}
}
