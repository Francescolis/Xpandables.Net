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
/// Provides the default implementation of <see cref="IDataConnectionScope"/>: over a <see cref="DbDataSource"/>, a
/// connection per command; over a <see cref="DbConnection"/>, that one connection for every command.
/// </summary>
/// <remarks>
/// <para>
/// Over a data source the scope holds no connection between commands: each <see cref="LeaseAsync"/> opens one
/// from the data source (its pool) and disposing the lease closes it. The scope pins one connection, lent to every
/// lease, while a transaction is active; for its whole lifetime once <see cref="Connection"/>,
/// <see cref="CreateCommand()"/> or <see cref="EnsureOpenAsync"/> is used, when created with
/// <c>pinConnection</c>, or when the data source is a private SQLite in-memory database (which exists only in its
/// connection).
/// </para>
/// <para>
/// Over a connection the scope is pinned to it from the start and takes ownership of it. Only one transaction can
/// be active at a time within a scope.
/// </para>
/// </remarks>
[Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed",
	Justification = "The open lock is deliberately never disposed; see its declaration. The data source belongs to its owner, not to the scope.")]
public sealed class DataConnectionScope : IDataConnectionScope
{
	private const string OverlappingLeaseMessage =
		"A command was started while another command or an open reader still holds the connection of this scope's " +
		"transaction. A transaction runs on one connection, one command at a time: finish reading (dispose the " +
		"reader or complete the enumeration) before the next command, and do not run commands of one transaction " +
		"concurrently (Task.WhenAll).";

	private readonly DbDataSource? _dataSource;
	private readonly Lock _sync = new();

	// The pinned connection: the scope's own when created over a connection, the transaction's while one is
	// active, or the one a caller asked for through Connection/CreateCommand()/EnsureOpenAsync.
	private DbConnection? _connection;

	// True when _connection is kept for the scope's lifetime rather than only for a transaction.
	private bool _pinned;

	// Leases of _connection not yet disposed.
	private int _leases;

	private DataTransaction? _currentTransaction;
	private int _disposed;

	// Never disposed: disposing it while a caller holds it made that caller's Release throw, and while
	// another waits left that caller hanging. It holds no unmanaged resource (AvailableWaitHandle is never
	// read), so collection is enough.
	private readonly SemaphoreSlim _openLock = new(1, 1);

	/// <summary>
	/// Initializes a scope pinned to <paramref name="connection"/>, which it takes ownership of.
	/// </summary>
	/// <param name="connection">The database connection to manage. May be open or closed; if closed, it is opened on
	/// first use.</param>
	/// <param name="dialect">The SQL dialect used for query generation and parameter type mapping.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is null.</exception>
	public DataConnectionScope(DbConnection connection, SqlDialect dialect)
	{
		_connection = connection ?? throw new ArgumentNullException(nameof(connection));
		_pinned = true;
		Dialect = dialect;
	}

	/// <summary>
	/// Initializes a scope that leases its connections from <paramref name="dataSource"/>.
	/// </summary>
	/// <param name="dataSource">The data source commands lease their connection from. The scope does not own it.</param>
	/// <param name="dialect">The SQL dialect used for query generation and parameter type mapping.</param>
	/// <param name="pinConnection"><see langword="true"/> to run every command of the scope on one connection, for
	/// session state (<c>SET</c> options, temporary tables) that must outlive a command. A private SQLite in-memory
	/// database is pinned whatever the value.</param>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="dataSource"/> is null.</exception>
	public DataConnectionScope(DbDataSource dataSource, SqlDialect dialect, bool pinConnection = false)
	{
		_dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
		_pinned = pinConnection || IsPrivateInMemoryDatabase(dialect, dataSource.ConnectionString);
		Dialect = dialect;
	}

	private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

	/// <inheritdoc />
	public DbConnection Connection
	{
		get
		{
			ObjectDisposedException.ThrowIf(IsDisposed, this);

			lock (_sync)
			{
				_pinned = true;
				return _connection ??= _dataSource!.CreateConnection();
			}
		}
	}

	/// <inheritdoc />
	public SqlDialect Dialect { get; }

	/// <inheritdoc />
	public IDataTransaction? CurrentTransaction => _currentTransaction;

	/// <inheritdoc />
	public bool HasActiveTransaction => _currentTransaction is { IsCompleted: false };

	/// <inheritdoc />
	/// <remarks>Opens <see cref="Connection"/>, pinning the scope. Only one concurrent caller opens it.</remarks>
	public ValueTask EnsureOpenAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		return OpenAsync(Connection, cancellationToken);
	}

	/// <inheritdoc/>
	/// <remarks>Opens <see cref="Connection"/>, pinning the scope. Only one concurrent caller opens it.</remarks>
	public void EnsureOpen()
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		Open(Connection);
	}

	/// <inheritdoc />
	public async ValueTask<DataConnectionLease> LeaseAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		DbConnection? pinned = AcquirePinned();
		if (pinned is null)
		{
			DbConnection connection = await _dataSource!.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
			return new DataConnectionLease(connection, Dialect, transaction: null, ownsConnection: true, onReleased: null);
		}

		try
		{
			await OpenAsync(pinned, cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			ReleasePinned();
			throw;
		}

		return new DataConnectionLease(pinned, Dialect, ActiveDbTransaction, ownsConnection: false, ReleasePinned);
	}

	/// <inheritdoc />
	public DataConnectionLease Lease()
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		DbConnection? pinned = AcquirePinned();
		if (pinned is null)
		{
			DbConnection connection = _dataSource!.OpenConnection();
			return new DataConnectionLease(connection, Dialect, transaction: null, ownsConnection: true, onReleased: null);
		}

		try
		{
			Open(pinned);
		}
		catch
		{
			ReleasePinned();
			throw;
		}

		return new DataConnectionLease(pinned, Dialect, ActiveDbTransaction, ownsConnection: false, ReleasePinned);
	}

	/// <inheritdoc />
	public async Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
		CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		ThrowIfTransactionActive();

		DbConnection? connection = PinnedOrNull();
		if (connection is null)
		{
			connection = AdoptForTransaction(
				await _dataSource!.OpenConnectionAsync(cancellationToken).ConfigureAwait(false));
		}

		try
		{
			await OpenAsync(connection, cancellationToken).ConfigureAwait(false);

			DbTransaction transaction = await connection
				.BeginTransactionAsync(isolationLevel, cancellationToken)
				.ConfigureAwait(false);

			_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted);
			return _currentTransaction;
		}
		catch
		{
			ReleaseIdleConnection();
			throw;
		}
	}

	/// <inheritdoc />
	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		ThrowIfTransactionActive();

		DbConnection connection = PinnedOrNull() ?? AdoptForTransaction(_dataSource!.OpenConnection());

		try
		{
			// The scope opens a pinned connection lazily; the asynchronous overload already opened it, this one
			// threw on a scope that had not run a command yet (every unit of work's first transaction).
			Open(connection);

			DbTransaction transaction = connection.BeginTransaction(isolationLevel);
			_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted);
			return _currentTransaction;
		}
		catch
		{
			ReleaseIdleConnection();
			throw;
		}
	}

	/// <inheritdoc />
	public DbCommand CreateCommand()
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		DbCommand command = Connection.CreateCommand();
		command.Transaction = ActiveDbTransaction;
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
		TakeConnection()?.Dispose();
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

		if (TakeConnection() is { } connection)
		{
			await connection.DisposeAsync().ConfigureAwait(false);
		}
	}

	private DbTransaction? ActiveDbTransaction =>
		_currentTransaction is { IsCompleted: false } transaction ? transaction.DbTransaction : null;

	/// <summary>
	/// Takes a lease of the pinned connection, pinning one first if the scope is pinned for its lifetime; returns
	/// <see langword="null"/> when the lease must come from the data source.
	/// </summary>
	private DbConnection? AcquirePinned()
	{
		lock (_sync)
		{
			if (_connection is null)
			{
				if (!_pinned)
				{
					return null;
				}

				_connection = _dataSource!.CreateConnection();
			}

			if (_leases > 0 && HasActiveTransaction)
			{
				throw new InvalidOperationException(OverlappingLeaseMessage);
			}

			_leases++;
			return _connection;
		}
	}

	private void ReleasePinned()
	{
		lock (_sync)
		{
			_leases--;
		}

		ReleaseIdleConnection();
	}

	/// <summary>The pinned connection, creating it when the scope is pinned for its lifetime; otherwise null.</summary>
	private DbConnection? PinnedOrNull()
	{
		lock (_sync)
		{
			if (_connection is null && _pinned)
			{
				_connection = _dataSource!.CreateConnection();
			}

			return _connection;
		}
	}

	/// <summary>Pins <paramref name="opened"/> for a transaction, unless a connection was pinned meanwhile.</summary>
	private DbConnection AdoptForTransaction(DbConnection opened)
	{
		DbConnection? surplus = null;
		DbConnection adopted;

		lock (_sync)
		{
			adopted = _connection ??= opened;
			if (!ReferenceEquals(adopted, opened))
			{
				surplus = opened;
			}
		}

		surplus?.Dispose();
		return adopted;
	}

	/// <summary>
	/// Gives the transaction's connection back once nothing needs it: no transaction, no lease, not pinned.
	/// </summary>
	private void ReleaseIdleConnection()
	{
		DbConnection? idle = null;

		lock (_sync)
		{
			if (!_pinned && _leases == 0 && _currentTransaction is null && !IsDisposed)
			{
				idle = _connection;
				_connection = null;
			}
		}

		idle?.Dispose();
	}

	private DbConnection? TakeConnection()
	{
		lock (_sync)
		{
			DbConnection? connection = _connection;
			_connection = null;
			return connection;
		}
	}

	private async ValueTask OpenAsync(DbConnection connection, CancellationToken cancellationToken)
	{
		if (IsUsable(connection.State))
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
			if (IsUsable(connection.State))
			{
				return;
			}

			if (connection.State is ConnectionState.Broken)
			{
				await connection.CloseAsync().ConfigureAwait(false);
			}

			await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_openLock.Release();
		}
	}

	private void Open(DbConnection connection)
	{
		if (IsUsable(connection.State))
		{
			return;
		}

		_openLock.Wait();

		try
		{
			ObjectDisposedException.ThrowIf(IsDisposed, this);

			// See OpenAsync: the unsynchronised fast path lets two callers reach here.
			if (IsUsable(connection.State))
			{
				return;
			}

			if (connection.State is ConnectionState.Broken)
			{
				connection.Close();
			}

			connection.Open();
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

	/// <summary>
	/// Whether <paramref name="connectionString"/> names a SQLite database that exists only in its connection: an
	/// in-memory database without a shared cache, or a temporary one (no file name). Each new connection to it is a
	/// new, empty database, so leasing a connection per command would lose everything between commands.
	/// </summary>
	private static bool IsPrivateInMemoryDatabase(SqlDialect dialect, string connectionString)
	{
		if (dialect != SqlDialect.SQLite)
		{
			return false;
		}

		DbConnectionStringBuilder builder = new();
		try
		{
			builder.ConnectionString = connectionString;
		}
		catch (ArgumentException)
		{
			return false;
		}

		string file = Value(builder, "Data Source") ?? Value(builder, "DataSource") ?? Value(builder, "Filename") ?? string.Empty;
		bool shared = string.Equals(Value(builder, "Cache"), "Shared", StringComparison.OrdinalIgnoreCase)
			|| file.Contains("cache=shared", StringComparison.OrdinalIgnoreCase);
		bool inMemory = string.Equals(Value(builder, "Mode"), "Memory", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(file, ":memory:", StringComparison.OrdinalIgnoreCase)
			|| file.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase)
			|| file.Contains("mode=memory", StringComparison.OrdinalIgnoreCase)
			|| file.Length == 0;

		return inMemory && !shared;

		static string? Value(DbConnectionStringBuilder builder, string key) =>
			builder.TryGetValue(key, out object? value) ? value?.ToString()?.Trim() : null;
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

		// A connection pinned only for the transaction goes back to the pool now, or when its last lease does.
		ReleaseIdleConnection();
	}
}
