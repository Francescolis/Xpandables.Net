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
/// Represents a scoped database connection that manages the connection lifecycle and optional transaction.
/// </summary>
/// <remarks>
/// <para>
/// This interface follows the scope pattern similar to <c>IServiceScope</c>, providing automatic 
/// disposal of the connection and any active transaction when the scope is disposed.
/// </para>
/// <para>
/// The scope ensures that:
/// <list type="bullet">
/// <item>A closed connection is opened on first use (<see cref="EnsureOpenAsync"/>, which every command of a repository calls)</item>
/// <item>A transaction still open when the scope is disposed is rolled back</item>
/// <item>Resources are released when the scope is disposed</item>
/// </list>
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await using var scope = await scopeFactory.CreateScopeAsync(cancellationToken);
/// await using var transaction = await scope.BeginTransactionAsync(cancellationToken: cancellationToken);
/// 
/// // Perform database operations...
/// 
/// await transaction.CommitAsync(cancellationToken);
/// </code>
/// </example>
public interface IDataConnectionScope : IDisposable, IAsyncDisposable
{
	/// <summary>
	/// Gets the database connection managed by this scope.
	/// </summary>
	/// <remarks>
	/// The connection may still be closed: a scope from <see cref="IDataConnectionScopeFactory.CreateScope"/> opens it on
	/// first use (<see cref="EnsureOpenAsync"/>). Do not dispose this connection directly; it will be disposed when the
	/// scope is disposed. A <see cref="DataConnectionScope"/> may close the connection between commands
	/// (<see cref="DataConnectionRelease.AfterCommand"/>): call <see cref="EnsureOpenAsync"/> before running a command you create. A reader
	/// opened on such a command is not an operation of the scope: while it is open, run no repository command on the scope, or
	/// keep the connection with a transaction or <see cref="DataConnectionRelease.OnDispose"/>.
	/// </remarks>
	DbConnection Connection { get; }

	/// <summary>
	/// Gets the SQL dialect used for query generation and parameter type mapping.
	/// </summary>
	SqlDialect Dialect { get; }

	/// <summary>
	/// Gets the dialect definition the scope's database is written with: the one set with <c>DataBuilder.UseSqlDialect</c>
	/// (a <see cref="SqliteDialect"/> with <see cref="SqliteDialect.SchemaAsAttachedDatabase"/>, for instance), otherwise
	/// the built-in definition of <see cref="Dialect"/>.
	/// </summary>
	/// <remarks>
	/// SQL written by hand for the scope's connection quotes and qualifies its names with this definition
	/// (<see cref="SqlDialectDefinition.QuoteIdentifier"/>, <see cref="SqlDialectDefinition.QualifyTable"/>), so that it
	/// names the same tables as the repositories of the database. Its <see cref="SqlDialectDefinition.Dialect"/> is
	/// <see cref="Dialect"/>.
	/// </remarks>
	SqlDialectDefinition Definition { get; }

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
	/// Begins a new database transaction asynchronously, or joins the active one.
	/// </summary>
	/// <remarks>
	/// While a transaction is active, the returned handle is a participant of it: its commit does nothing, and its
	/// rollback — or its disposal without a commit — marks the active transaction rollback-only. Inside an ambient
	/// <see cref="Transactions.Transaction"/> the connection enlists in it and the returned handle's commit does nothing.
	/// </remarks>
	/// <param name="isolationLevel">The isolation level for the transaction.
	/// Defaults to <see cref="IsolationLevel.Unspecified"/>, the provider's default.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task representing the asynchronous operation, containing the transaction.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown when a transaction is already active in this scope at another isolation level than the one asked for.
	/// </exception>
	Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Begins a new database transaction synchronously, or joins the active one (see <see cref="BeginTransactionAsync"/>).
	/// </summary>
	/// <param name="isolationLevel">The isolation level for the transaction.
	/// Defaults to <see cref="IsolationLevel.Unspecified"/>, the provider's default.</param>
	/// <returns>The database transaction.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown when a transaction is already active in this scope at another isolation level than the one asked for.
	/// </exception>
	IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified);

	/// <summary>
	/// Opens a savepoint in the active transaction: rolling the returned handle back undoes only the work done since, and
	/// the transaction can still commit; committing it releases the savepoint. Without an active transaction it begins
	/// one, exactly like <see cref="BeginTransactionAsync"/>.
	/// </summary>
	/// <param name="name">The savepoint name (letters, digits and underscores), or <see langword="null"/> for a generated one.</param>
	/// <param name="cancellationToken">The cancellation token.</param>
	/// <returns>The savepoint handle.</returns>
	/// <exception cref="NotSupportedException">The scope or its provider does not support savepoints.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not an identifier.</exception>
	Task<IDataTransaction> BeginSavepointAsync(string? name = null, CancellationToken cancellationToken = default) =>
		Task.FromException<IDataTransaction>(new NotSupportedException($"{GetType().Name} does not support savepoints."));

	/// <summary>
	/// Opens a savepoint in the active transaction, or begins a transaction when none is active.
	/// See <see cref="BeginSavepointAsync"/>.
	/// </summary>
	/// <param name="name">The savepoint name (letters, digits and underscores), or <see langword="null"/> for a generated one.</param>
	/// <returns>The savepoint handle.</returns>
	/// <exception cref="NotSupportedException">The scope or its provider does not support savepoints.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is not an identifier.</exception>
	IDataTransaction BeginSavepoint(string? name = null) =>
		throw new NotSupportedException($"{GetType().Name} does not support savepoints.");

	/// <summary>
	/// Ensures the database connection is open, opening it asynchronously if needed.
	/// </summary>
	/// <remarks>
	/// This method is idempotent — calling it on an already-open connection is a no-op.
	/// Implementations should be thread-safe for concurrent callers.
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
	/// Creates a database command associated with this scope's connection and transaction.
	/// </summary>
	/// <returns>A new <see cref="DbCommand"/> configured with the connection and current transaction.</returns>
	/// <remarks>
	/// A <see cref="DataConnectionScope"/> may close the connection between commands (<see cref="DataConnectionRelease.AfterCommand"/>):
	/// call <see cref="EnsureOpenAsync"/> before running a command you create. A reader opened on it is not an operation of the scope: while it is
	/// open, run no repository command on the scope, or keep the connection with a transaction or <see cref="DataConnectionRelease.OnDispose"/>.
	/// </remarks>
	DbCommand CreateCommand();

	/// <summary>
	/// Creates a database command using the information provided by the specified SQL query result.
	/// </summary>
	/// <param name="queryResult">The SQL query result that contains the necessary information to construct the database command. Cannot be null.</param>
	/// <returns>A <see cref="DbCommand"/> instance that represents the command to be executed against the database.</returns>
	DbCommand CreateCommand(SqlQueryResult queryResult);
}
