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
using System.Diagnostics.CodeAnalysis;

namespace System.Data;

/// <summary>
/// An open connection lent by an <see cref="IDataConnectionScope"/> for one command, or for one reader until it is
/// disposed. Disposing the lease gives the connection back.
/// </summary>
/// <remarks>
/// <para>
/// Outside a transaction a <see cref="DataConnectionScope"/> over a <see cref="DbDataSource"/> lends a connection of
/// its own to each lease, and disposing the lease closes it (returning it to the provider's pool). Inside a
/// transaction, or when the scope is pinned to one connection, every lease lends that connection and disposing the
/// lease leaves it open.
/// </para>
/// <para>Commands created by the lease carry <see cref="Transaction"/>. Do not dispose <see cref="Connection"/>
/// yourself; dispose the lease.</para>
/// </remarks>
public sealed class DataConnectionLease : IDisposable, IAsyncDisposable
{
	private readonly DbConnection _connection;
	private readonly bool _ownsConnection;
	private readonly Action? _onReleased;
	private int _released;

	/// <summary>
	/// Initializes a lease that borrows <paramref name="connection"/>: disposing it leaves the connection open.
	/// </summary>
	/// <remarks>For a custom <see cref="IDataConnectionScope"/> that holds one connection for its lifetime.</remarks>
	/// <param name="connection">The open connection lent.</param>
	/// <param name="dialect">The SQL dialect of the connection.</param>
	/// <param name="transaction">The transaction the lease's commands run in, if any.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is null.</exception>
	public DataConnectionLease(DbConnection connection, SqlDialect dialect, DbTransaction? transaction = null)
		: this(connection, dialect, transaction, ownsConnection: false, onReleased: null)
	{
	}

	internal DataConnectionLease(
		DbConnection connection,
		SqlDialect dialect,
		DbTransaction? transaction,
		bool ownsConnection,
		Action? onReleased)
	{
		_connection = connection ?? throw new ArgumentNullException(nameof(connection));
		Dialect = dialect;
		Transaction = transaction;
		_ownsConnection = ownsConnection;
		_onReleased = onReleased;
	}

	/// <summary>Gets the open connection lent by the lease.</summary>
	/// <exception cref="ObjectDisposedException">Thrown when the lease has been disposed.</exception>
	public DbConnection Connection
	{
		get
		{
			ObjectDisposedException.ThrowIf(Volatile.Read(ref _released) != 0, this);
			return _connection;
		}
	}

	/// <summary>Gets the SQL dialect of the connection.</summary>
	public SqlDialect Dialect { get; }

	/// <summary>Gets the transaction the lease's commands run in, or <see langword="null"/> outside one.</summary>
	public DbTransaction? Transaction { get; }

	/// <summary>
	/// Gets a value indicating whether the lease lends the scope's pinned connection — shared with the scope's
	/// other leases, one command at a time, and left open by this one — rather than a connection of its own.
	/// </summary>
	public bool IsPinned => !_ownsConnection;

	/// <summary>Creates a command on the lent connection, in <see cref="Transaction"/>.</summary>
	/// <returns>A new command; the caller disposes it.</returns>
	public DbCommand CreateCommand()
	{
		DbCommand command = Connection.CreateCommand();
		command.Transaction = Transaction;
		return command;
	}

	/// <summary>Creates a command on the lent connection, in <see cref="Transaction"/>, with the text and parameters of
	/// <paramref name="queryResult"/>.</summary>
	/// <param name="queryResult">The statement and its parameters.</param>
	/// <returns>A new command; the caller disposes it.</returns>
	[SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The text is a SqlQueryResult: produced by the SQL builders, which quote identifiers and send every value as a parameter, or written by the caller, whose statement it is by contract. No value is concatenated here.")]
	public DbCommand CreateCommand(SqlQueryResult queryResult)
	{
		DbCommand command = CreateCommand();
		command.CommandText = queryResult.Sql;
		queryResult.ApplyParameters(command, Dialect);
		return command;
	}

	/// <inheritdoc />
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _released, 1) != 0)
		{
			return;
		}

		try
		{
			if (_ownsConnection)
			{
				_connection.Dispose();
			}
		}
		finally
		{
			_onReleased?.Invoke();
		}
	}

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _released, 1) != 0)
		{
			return;
		}

		try
		{
			if (_ownsConnection)
			{
				await _connection.DisposeAsync().ConfigureAwait(false);
			}
		}
		finally
		{
			_onReleased?.Invoke();
		}
	}
}
