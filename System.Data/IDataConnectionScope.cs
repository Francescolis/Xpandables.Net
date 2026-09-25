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
/// Represents the database access of one unit of work: the connections its commands run on, and its optional
/// transaction.
/// </summary>
/// <remarks>
/// <para>
/// Commands take their connection with <see cref="LeaseAsync"/> and give it back by disposing the lease. The
/// default implementation, <see cref="DataConnectionScope"/>, leases a pooled connection per command, so the scope
/// holds none between commands and independent commands may run concurrently. It pins one connection — every
/// lease then lends that connection — while a transaction is active, once <see cref="Connection"/>,
/// <see cref="CreateCommand()"/> or <see cref="EnsureOpenAsync"/> has been used, and for a database that lives in
/// its connection (a private SQLite in-memory database).
/// </para>
/// <para>
/// Inside a transaction the scope runs one command at a time: a lease requested while another lease of the
/// transaction's connection is still held (a command in flight, or a reader not yet disposed) throws
/// <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// Disposing the scope disposes its active transaction, rolling it back if it was not committed, and its pinned
/// connection.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await using var scope = await scopeFactory.CreateScopeAsync(cancellationToken);
/// await using var transaction = await scope.BeginTransactionAsync(cancellationToken);
/// 
/// // Perform database operations...
/// 
/// await transaction.CommitAsync(cancellationToken);
/// </code>
/// </example>
public interface IDataConnectionScope : IDisposable, IAsyncDisposable
{
	/// <summary>
	/// Gets the connection the scope is pinned to, pinning it first if it was not.
	/// </summary>
	/// <remarks>
	/// For code that needs one connection across commands — session state such as <c>SET</c> options or temporary
	/// tables. The connection may still be closed; <see cref="EnsureOpenAsync"/> opens it. Do not dispose it; it is
	/// disposed with the scope. Commands that do not need it should use <see cref="LeaseAsync"/>.
	/// </remarks>
	DbConnection Connection { get; }

	/// <summary>
	/// Gets the SQL dialect used for query generation and parameter type mapping.
	/// </summary>
	SqlDialect Dialect { get; }

	/// <summary>
	/// Gets the current active transaction, if any.
	/// </summary>
	/// <remarks>
	/// Returns <see langword="null"/> if no transaction has been started or if the 
	/// transaction has been committed or rolled back.
	/// </remarks>
	IDataTransaction? CurrentTransaction { get; }

	/// <summary>
	/// Gets a value indicating whether a transaction is currently active.
	/// </summary>
	bool HasActiveTransaction { get; }

	/// <summary>
	/// Begins a new database transaction asynchronously.
	/// </summary>
	/// <param name="isolationLevel">The isolation level for the transaction. 
	/// Defaults to <see cref="IsolationLevel.ReadCommitted"/>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task representing the asynchronous operation, containing the transaction.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown when a transaction is already active in this scope.
	/// </exception>
	Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Begins a new database transaction synchronously.
	/// </summary>
	/// <param name="isolationLevel">The isolation level for the transaction. 
	/// Defaults to <see cref="IsolationLevel.ReadCommitted"/>.</param>
	/// <returns>The database transaction.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown when a transaction is already active in this scope.
	/// </exception>
	IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted);

	/// <summary>
	/// Ensures the database connection is open, opening it asynchronously if needed.
	/// </summary>
	/// <remarks>
	/// Opens <see cref="Connection"/>, pinning the scope. This method is idempotent — calling it on an already-open
	/// connection is a no-op. Implementations should be thread-safe for concurrent callers.
	/// </remarks>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A value task that completes when the connection is open.</returns>
	async ValueTask EnsureOpenAsync(CancellationToken cancellationToken = default)
	{
		if (Connection.State is ConnectionState.Open
			or ConnectionState.Connecting
			or ConnectionState.Executing
			or ConnectionState.Fetching)
		{
			return;
		}

		if (Connection.State is ConnectionState.Broken)
		{
			await Connection.CloseAsync().ConfigureAwait(false);
		}

		await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Ensures that the underlying database connection is open, opening it if necessary.
	/// </summary>
	/// <remarks>This method checks the current state of the connection and opens it only if it is not already open.
	/// Calling this method multiple times is safe and will not result in multiple open operations if the connection is
	/// already open.</remarks>
	void EnsureOpen()
	{
		if (Connection.State is ConnectionState.Open
			or ConnectionState.Connecting
			or ConnectionState.Executing
			or ConnectionState.Fetching)
		{
			return;
		}

		if (Connection.State is ConnectionState.Broken)
		{
			Connection.Close();
		}

		Connection.Open();
	}

	/// <summary>
	/// Leases an open connection for one command, or for one reader until it is disposed.
	/// </summary>
	/// <remarks>
	/// <para>Dispose the lease as soon as the command, or the reader, is done: that is what gives the connection
	/// back. Commands created by the lease carry the scope's current transaction.</para>
	/// <para>This default implementation, for scopes that hold one connection for their lifetime, opens
	/// <see cref="Connection"/> and lends it; disposing the lease leaves it open.</para>
	/// </remarks>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The lease of an open connection.</returns>
	/// <exception cref="InvalidOperationException">Thrown when a transaction is active and its connection is still
	/// leased.</exception>
	async ValueTask<DataConnectionLease> LeaseAsync(CancellationToken cancellationToken = default)
	{
		await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
		return new DataConnectionLease(Connection, Dialect, ActiveDbTransaction(CurrentTransaction));
	}

	/// <summary>
	/// Leases an open connection for one command, or for one reader until it is disposed.
	/// </summary>
	/// <remarks>The synchronous counterpart of <see cref="LeaseAsync"/>, with the same rules.</remarks>
	/// <returns>The lease of an open connection.</returns>
	/// <exception cref="InvalidOperationException">Thrown when a transaction is active and its connection is still
	/// leased.</exception>
	DataConnectionLease Lease()
	{
		EnsureOpen();
		return new DataConnectionLease(Connection, Dialect, ActiveDbTransaction(CurrentTransaction));
	}

	private static DbTransaction? ActiveDbTransaction(IDataTransaction? transaction) =>
		transaction is { IsCompleted: false } active ? active.DbTransaction : null;

	/// <summary>
	/// Creates a database command on the scope's pinned <see cref="Connection"/>, in its current transaction.
	/// </summary>
	/// <remarks>Pins the scope, as <see cref="Connection"/> does. The command does not open the connection; call
	/// <see cref="EnsureOpenAsync"/> first. Prefer a command from <see cref="LeaseAsync"/>.</remarks>
	/// <returns>A new <see cref="DbCommand"/> configured with the connection and current transaction.</returns>
	DbCommand CreateCommand();

	/// <summary>
	/// Creates a database command on the scope's pinned <see cref="Connection"/>, in its current transaction, with
	/// the text and parameters of the specified SQL query result.
	/// </summary>
	/// <remarks>Pins the scope, as <see cref="CreateCommand()"/> does. Prefer a command from
	/// <see cref="LeaseAsync"/>.</remarks>
	/// <param name="queryResult">The SQL query result that contains the necessary information to construct the database command. Cannot be null.</param>
	/// <returns>A <see cref="DbCommand"/> instance that represents the command to be executed against the database.</returns>
	DbCommand CreateCommand(SqlQueryResult queryResult);
}
