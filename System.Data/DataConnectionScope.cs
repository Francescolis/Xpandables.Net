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
/// Provides a default implementation of <see cref="IDataConnectionScope"/> that manages the 
/// lifecycle of a database connection and its associated transaction.
/// </summary>
/// <remarks>
/// <para>
/// The scope takes ownership of the connection and will dispose it when the scope is disposed.
/// Only one transaction can be active at a time within a scope.
/// </para>
/// </remarks>
/// <param name="connection">The database connection to manage. May be open or closed;
/// if closed, it will be opened lazily on first use via <see cref="EnsureOpenAsync"/>.</param>
/// <param name="dialect">The SQL dialect used for query generation and parameter type mapping.</param>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is null.</exception>
[Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
	Justification = "The open lock is deliberately never disposed; see its declaration.")]
public sealed class DataConnectionScope(DbConnection connection, SqlDialect dialect) : IDataConnectionScope
{
	private readonly DbConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
	private DataTransaction? _currentTransaction;
	private int _disposed;

	// Never disposed: disposing it while a caller holds it made that caller's Release throw, and while
	// another waits left that caller hanging. It holds no unmanaged resource (AvailableWaitHandle is never
	// read), so collection is enough.
	private readonly SemaphoreSlim _openLock = new(1, 1);

	private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

	/// <inheritdoc />
	public DbConnection Connection
	{
		get
		{
			ObjectDisposedException.ThrowIf(IsDisposed, this);
			return _connection;
		}
	}

	/// <inheritdoc />
	public SqlDialect Dialect { get; } = dialect;

	/// <inheritdoc />
	/// <remarks>
	/// This implementation uses a <see cref="SemaphoreSlim"/> to ensure only one
	/// concurrent caller opens the connection, making it safe for use from
	/// multiple async code paths.
	/// </remarks>
	public async ValueTask EnsureOpenAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		if (IsUsable(_connection.State))
		{
			return;
		}

		await _openLock.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			// A caller that waited while the scope was disposed stops here, with the scope's own exception.
			ObjectDisposedException.ThrowIf(IsDisposed, this);

			// Re-check under the lock. The fast path above is deliberately unsynchronised, so two
			// callers can both reach this point; without this check the second one would call
			// OpenAsync on an already-open connection and get an InvalidOperationException.
			if (IsUsable(_connection.State))
			{
				return;
			}

			if (_connection.State is ConnectionState.Broken)
			{
				await _connection.CloseAsync().ConfigureAwait(false);
			}

			await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_openLock.Release();
		}
	}

	private static bool IsUsable(ConnectionState state) =>
		state is ConnectionState.Open
			or ConnectionState.Connecting
			or ConnectionState.Executing
			or ConnectionState.Fetching;

	/// <inheritdoc/>
	/// <remarks>
	/// This implementation uses a <see cref="SemaphoreSlim"/> to ensure only one
	/// concurrent caller opens the connection, making it safe for use from
	/// multiple async code paths.
	/// </remarks>/// 
	public void EnsureOpen()
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		if (IsUsable(_connection.State))
		{
			return;
		}

		_openLock.Wait();

		try
		{
			ObjectDisposedException.ThrowIf(IsDisposed, this);

			// See EnsureOpenAsync: the unsynchronised fast path lets two callers reach here.
			if (IsUsable(_connection.State))
			{
				return;
			}

			if (_connection.State is ConnectionState.Broken)
			{
				_connection.Close();
			}

			_connection.Open();
		}
		finally
		{
			_openLock.Release();
		}
	}

	/// <inheritdoc />
	public IDataTransaction? CurrentTransaction => _currentTransaction;

	/// <inheritdoc />
	public bool HasActiveTransaction => _currentTransaction is { IsCompleted: false };

	/// <inheritdoc />
	public async Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ThrowIfTransactionActive();

		await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);

		DbTransaction transaction = await _connection
			.BeginTransactionAsync(isolationLevel, cancellationToken)
			.ConfigureAwait(false);

		_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted);
		return _currentTransaction;
	}

	/// <inheritdoc />
	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
	{
		ThrowIfDisposed();
		ThrowIfTransactionActive();

		// The scope opens its connection lazily; the asynchronous overload already opened it, this one
		// threw on a scope that had not run a command yet (every unit of work's first transaction).
		EnsureOpen();

		DbTransaction transaction = _connection.BeginTransaction(isolationLevel);
		_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted);
		return _currentTransaction;
	}

	/// <inheritdoc />
	public DbCommand CreateCommand()
	{
		ThrowIfDisposed();

		DbCommand command = _connection.CreateCommand();

		if (_currentTransaction is { IsCompleted: false })
		{
			command.Transaction = _currentTransaction.DbTransaction;
		}

		return command;
	}

	/// <inheritdoc/>
	[Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The text is a SqlQueryResult: produced by the SQL builders, which quote identifiers and send every value as a parameter, or written by the caller, whose statement it is by contract. No value is concatenated here.")]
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
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		// Dispose the current transaction first
		if (_currentTransaction is IDisposable disposableTransaction)
		{
			disposableTransaction.Dispose();
		}

		_currentTransaction = null;
		_connection.Dispose();
	}

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		// Dispose the current transaction first
		if (_currentTransaction is IAsyncDisposable asyncDisposableTransaction)
		{
			await asyncDisposableTransaction.DisposeAsync().ConfigureAwait(false);
		}
		else if (_currentTransaction is IDisposable disposableTransaction)
		{
			disposableTransaction.Dispose();
		}

		_currentTransaction = null;
		await _connection.DisposeAsync().ConfigureAwait(false);
	}

	private void ThrowIfDisposed()
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
	}

	private void ThrowIfTransactionActive()
	{
		if (HasActiveTransaction)
		{
			throw new InvalidOperationException(
				"A transaction is already active in this scope. " +
				"Complete or dispose the current transaction before starting a new one.");
		}
	}

	private void OnTransactionCompleted()
	{
		// Clear the current transaction reference when it's completed so a new one can be started in
		// the same scope — and dispose the completed one on the way out. Dropping the reference alone
		// meant that after a commit the scope could no longer clean it up, so unless the caller had
		// written 'await using' the DbTransaction survived until finalization.
		DataTransaction? completed = _currentTransaction;
		_currentTransaction = null;

		completed?.Dispose();
	}
}
