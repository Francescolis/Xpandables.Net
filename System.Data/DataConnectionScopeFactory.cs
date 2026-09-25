﻿/*******************************************************************************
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
/// <see cref="CreateScope"/> and <see cref="CreateScopeAsync"/> create a scope that leases a connection per command
/// from the factory's <see cref="IDataConnectionFactory.DataSource"/> (pinning one only for a transaction, or for
/// the scope's lifetime when the factory was created with <c>pinConnection</c>). <see cref="CreateOpenScope"/> and
/// <see cref="CreateOpenScopeAsync"/> open a connection first and create a scope pinned to it.
/// </para>
/// </remarks>
public sealed class DataConnectionScopeFactory : IDataConnectionScopeFactory
{
	private readonly IDataConnectionFactory _connectionFactory;
	private readonly bool _pinConnection;

	/// <summary>
	/// Initializes a factory whose scopes lease a connection per command.
	/// </summary>
	/// <param name="connectionFactory">The factory used to create database connections.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="connectionFactory"/> is null.</exception>
	public DataConnectionScopeFactory(IDataConnectionFactory connectionFactory)
		: this(connectionFactory, pinConnection: false)
	{
	}

	/// <summary>
	/// Initializes a factory whose scopes lease a connection per command, or keep one for their lifetime.
	/// </summary>
	/// <param name="connectionFactory">The factory used to create database connections.</param>
	/// <param name="pinConnection"><see langword="true"/> to run every command of a scope on one connection, for
	/// session state (<c>SET</c> options, temporary tables) that must outlive a command.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="connectionFactory"/> is null.</exception>
	public DataConnectionScopeFactory(IDataConnectionFactory connectionFactory, bool pinConnection)
	{
		_connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
		_pinConnection = pinConnection;
	}

	/// <inheritdoc />
	public Task<IDataConnectionScope> CreateScopeAsync(CancellationToken cancellationToken = default) =>
		Task.FromResult(CreateScope());

	/// <inheritdoc/>
	public async Task<IDataConnectionScope> CreateOpenScopeAsync(CancellationToken cancellationToken = default)
	{
		DbConnection connection = await _connectionFactory
			.CreateOpenConnectionAsync(cancellationToken)
			.ConfigureAwait(false);

		return new DataConnectionScope(connection, _connectionFactory.Dialect);
	}

	/// <inheritdoc />
	public IDataConnectionScope CreateScope() =>
		new DataConnectionScope(_connectionFactory.DataSource, _connectionFactory.Dialect, _pinConnection);

	/// <inheritdoc />
	public IDataConnectionScope CreateOpenScope() =>
		new DataConnectionScope(_connectionFactory.CreateOpenConnection(), _connectionFactory.Dialect);
}
