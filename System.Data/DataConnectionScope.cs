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

using Microsoft.Extensions.Logging;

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
/// <param name="options">How the scope runs its commands (<c>DataBuilder</c> fills it per database), or <see langword="null"/> for the defaults.</param>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="connection"/> is null.</exception>
public sealed class DataConnectionScope(DbConnection connection, SqlDialect dialect, DataConnectionScopeOptions? options = null)
	: IDataConnectionScope
{
	private readonly DbConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
	private readonly DataConnectionScopeOptions _options = options ?? DataConnectionScopeOptions.Default;
	private DataTransaction? _currentTransaction;
	private int _savepointCount;
	private Transactions.Transaction? _enlistedIn;
	private bool _isDisposed;
	private readonly SemaphoreSlim _openLock = new(1, 1);
	private readonly SqlDialectDefinition _definition = SqlDialectDefinition.Of(dialect);

	// The repository commands running (EnterOperation, ExitOperationAsync); more than one only where MARS allows it.
	private int _operations;

	// Whether the scope opened the connection itself: only then may it close it before disposal (DataConnectionRelease).
	private bool _openedHere;

	private ILogger? _transactionLogger;
	private readonly bool _allowsOverlap = AllowsOverlap(connection.ConnectionString);

	// A database that lives only with its connection (a private in-memory SQLite database) keeps it until disposal (SqlDialectDefinition.KeepsConnectionOpen).
	private readonly bool _keepsOpen = SqlDialectDefinition.Of(dialect).KeepsConnectionOpen(connection.ConnectionString);

	// Savepoint statements waiting for the next command, where the dialect defers them: a savepoint and its release travel
	// with the command that follows them instead of a round trip each.
	private readonly List<(string Savepoint, bool Release)> _pending = [];

	// The last command that took the waiting statements (WithPending), and those statements: put back if it fails unsent.
	private DbCommand? _carrier;
	private (string Savepoint, bool Release)[] _carried = [];

	/// <summary>The logger of the scope's transactions, created once from the options' logger factory.</summary>
	private ILogger? TransactionLogger => _transactionLogger ??= _options.LoggerFactory?.CreateLogger<DataTransaction>();

	/// <summary>
	/// Initializes a scope over <paramref name="connection"/> written for a custom dialect definition (its savepoint name
	/// limit, for instance, applies).
	/// </summary>
	/// <param name="connection">The database connection to manage.</param>
	/// <param name="definition">The dialect definition; its <see cref="SqlDialectDefinition.Dialect"/> is the scope's dialect.</param>
	/// <param name="options">How the scope runs its commands (<c>DataBuilder</c> fills it per database), or <see langword="null"/> for the defaults.</param>
	/// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="definition"/> is
	/// <see langword="null"/>.</exception>
	public DataConnectionScope(DbConnection connection, SqlDialectDefinition definition, DataConnectionScopeOptions? options = null)
		: this(connection, (definition ?? throw new ArgumentNullException(nameof(definition))).Dialect, options)
	{
		_definition = definition;
		_keepsOpen = definition.KeepsConnectionOpen(_connection.ConnectionString);
	}

	/// <inheritdoc />
	public DbConnection Connection
	{
		get
		{
			ObjectDisposedException.ThrowIf(_isDisposed, this);
			return _connection;
		}
	}

	/// <inheritdoc />
	public SqlDialect Dialect { get; } = dialect;

	/// <inheritdoc />
	public SqlDialectDefinition Definition => _definition;

	/// <inheritdoc />
	/// <remarks>
	/// This implementation uses a <see cref="SemaphoreSlim"/> to ensure only one
	/// concurrent caller opens the connection, making it safe for use from
	/// multiple async code paths.
	/// </remarks>
	public async ValueTask EnsureOpenAsync(CancellationToken cancellationToken = default)
	{
		ObjectDisposedException.ThrowIf(_isDisposed, this);

		if (IsUsable(_connection.State))
		{
			return;
		}

		await _openLock.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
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
			_openedHere = true;

			// Opening enlists the connection in the ambient transaction, if there is one.
			_enlistedIn = Transactions.Transaction.Current;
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
	/// </remarks>
	public void EnsureOpen()
	{
		ObjectDisposedException.ThrowIf(_isDisposed, this);

		if (IsUsable(_connection.State))
		{
			return;
		}

		_openLock.Wait();

		try
		{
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
			_openedHere = true;
			_enlistedIn = Transactions.Transaction.Current;
		}
		finally
		{
			_openLock.Release();
		}
	}

	/// <inheritdoc />
	public IDataTransaction? CurrentTransaction => _currentTransaction;

	/// <inheritdoc />
	/// <remarks>An ambient <see cref="Transactions.Transaction"/> the connection is enlisted in counts while it is active.</remarks>
	public bool HasActiveTransaction =>
		_currentTransaction is { IsCompleted: false }
		|| (_enlistedIn is { } ambient
			&& ambient.Equals(Transactions.Transaction.Current)
			&& ambient.TransactionInformation.Status == Transactions.TransactionStatus.Active);

	/// <inheritdoc />
	[Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The participant is returned: the caller owns it.")]
	public async Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		if (TryJoin(isolationLevel) is { } participant)
		{
			return participant;
		}

		await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);

		// Inside an ambient transaction the connection takes part in it; a local one would conflict with it.
		if (Transactions.Transaction.Current is { } ambient)
		{
			return JoinAmbient(ambient);
		}

		DbTransaction transaction = await _connection
			.BeginTransactionAsync(isolationLevel, cancellationToken)
			.ConfigureAwait(false);

		_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted, TransactionLogger) { Dialect = Dialect };
		return _currentTransaction;
	}

	/// <inheritdoc />
	[Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The participant is returned: the caller owns it.")]
	public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified)
	{
		ThrowIfDisposed();
		if (TryJoin(isolationLevel) is { } participant)
		{
			return participant;
		}

		EnsureOpen();

		if (Transactions.Transaction.Current is { } ambient)
		{
			return JoinAmbient(ambient);
		}

		DbTransaction transaction = _connection.BeginTransaction(isolationLevel);
		_currentTransaction = new DataTransaction(transaction, OnTransactionCompleted, TransactionLogger) { Dialect = Dialect };
		return _currentTransaction;
	}

	/// <inheritdoc />
	public async Task<IDataTransaction> BeginSavepointAsync(string? name = null, CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		// Without a local transaction, a savepoint would begin one — inside an ambient transaction, a handle of that ambient
		// transaction, which has no savepoints. A local transaction under an ambient scope it never joined still takes one.
		if (_currentTransaction is not { IsCompleted: false } && Transactions.Transaction.Current is not null)
		{
			throw new NotSupportedException(
				"A savepoint needs a local transaction: the connection is enlisted in an ambient System.Transactions transaction.");
		}
		if (_currentTransaction is not { IsCompleted: false } outer)
		{
			return await BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		}

		string savepoint = SavepointName(name);
		if (_definition.DefersSavepoints)
		{
			_pending.Add((savepoint, false));
			return new DataSavepoint(outer, savepoint, this);
		}

		await outer.DbTransaction.SaveAsync(savepoint, cancellationToken).ConfigureAwait(false);
		return new DataSavepoint(outer, savepoint);
	}

	/// <inheritdoc />
	public IDataTransaction BeginSavepoint(string? name = null)
	{
		ThrowIfDisposed();
		// Without a local transaction, a savepoint would begin one — inside an ambient transaction, a handle of that ambient
		// transaction, which has no savepoints. A local transaction under an ambient scope it never joined still takes one.
		if (_currentTransaction is not { IsCompleted: false } && Transactions.Transaction.Current is not null)
		{
			throw new NotSupportedException(
				"A savepoint needs a local transaction: the connection is enlisted in an ambient System.Transactions transaction.");
		}
		if (_currentTransaction is not { IsCompleted: false } outer)
		{
			return BeginTransaction();
		}

		string savepoint = SavepointName(name);
		if (_definition.DefersSavepoints)
		{
			_pending.Add((savepoint, false));
			return new DataSavepoint(outer, savepoint, this);
		}

		outer.DbTransaction.Save(savepoint);
		return new DataSavepoint(outer, savepoint);
	}

	/// <summary>
	/// Validates or generates a savepoint name. Providers write the name into SQL, so only identifier characters are
	/// accepted. Support is not read from <see cref="DbTransaction.SupportsSavepoints"/>: SqlClient and MySqlConnector
	/// implement savepoints but report false; a provider without them throws <see cref="NotSupportedException"/> from
	/// <see cref="DbTransaction.Save(string)"/>.
	/// </summary>
	private string SavepointName(string? name)
	{
		if (name is null)
		{
			return $"xp_sp_{Interlocked.Increment(ref _savepointCount)}";
		}

		if (!(name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
		{
			throw new ArgumentException("A savepoint name contains only letters, digits and underscores, and does not start with a digit.", nameof(name));
		}

		int limit = _definition.MaxSavepointNameLength;
		return name.Length <= limit
			? name
			: throw new ArgumentException($"A savepoint name has at most {limit} characters on {Dialect}.", nameof(name));
	}

	/// <inheritdoc />
	/// <remarks>
	/// <para>The caller writes the command's text: a savepoint statement still waiting is sent first, so that the command
	/// runs inside it.</para>
	/// <para>Every command the scope creates gets the options' timeout, then goes to their <c>ConfigureCommand</c>: this one,
	/// <see cref="CreateCommand(SqlQueryResult)"/>'s, the repositories' SQL, raw text and procedures, and the command that
	/// sends waiting savepoint statements. An exception it throws reaches the caller, and the command it was configuring is
	/// disposed. A <see cref="DbBatch"/> (the queries of <c>QueryAsync(queries)</c> where the provider batches them) gets the timeout
	/// but is not configured: its <see cref="DbBatchCommand"/>s are not <see cref="DbCommand"/>s.</para>
	/// </remarks>
	[Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Savepoint statements over validated names.")]
	public DbCommand CreateCommand()
	{
		// The waiting statements go first: a failure there leaves no command handed out.
		if (_pending.Count > 0)
		{
			using DbCommand pending = NewCommand();
			pending.CommandText = WithPending(string.Empty);
			_ = pending.ExecuteNonQuery();
		}

		return NewCommand();
	}

	/// <summary>A command on the connection, in the current transaction, configured by the scope's hook; the savepoint
	/// statements waiting are left for <see cref="WithPending"/>.</summary>
	internal DbCommand NewCommand()
	{
		ThrowIfDisposed();

		DbCommand command = _connection.CreateCommand();

		if (_currentTransaction is { IsCompleted: false })
		{
			command.Transaction = _currentTransaction.DbTransaction;
		}

		try
		{
			if (_options.CommandTimeout is { } timeout)
			{
				command.CommandTimeout = DataConnectionScopeOptions.Seconds(timeout);
			}

			_options.ConfigureCommand?.Invoke(command);
		}
		catch
		{
			command.Dispose();
			throw;
		}

		return command;
	}

	/// <summary>A batch on the connection, in the current transaction (the savepoint statements waiting are sent first by
	/// <see cref="SendPendingAsync"/>).</summary>
	internal DbBatch NewBatch()
	{
		ThrowIfDisposed();

		DbBatch batch = _connection.CreateBatch();

		if (_currentTransaction is { IsCompleted: false })
		{
			batch.Transaction = _currentTransaction.DbTransaction;
		}

		try
		{
			if (_options.CommandTimeout is { } timeout)
			{
				batch.Timeout = DataConnectionScopeOptions.Seconds(timeout);
			}
		}
		catch
		{
			batch.Dispose();
			throw;
		}

		return batch;
	}

	/// <summary>Whether savepoint statements wait to be sent (only inside a local transaction, where the dialect defers them).</summary>
	internal bool HasPending => _pending.Count > 0;

	/// <summary>Sends the savepoint statements waiting, if any, on their own.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Savepoint statements over validated names.")]
	internal async ValueTask SendPendingAsync(CancellationToken cancellationToken)
	{
		if (_pending.Count == 0)
		{
			return;
		}

		// A send cancelled before it starts must not take the statements: the next command carries them.
		cancellationToken.ThrowIfCancellationRequested();

		DbCommand pending = NewCommand();
		await using (pending.ConfigureAwait(false))
		{
			pending.CommandText = WithPending(string.Empty);
			_ = await pending.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>The text of a command with the savepoint statements waiting before it, which it then carries. Given the
	/// <paramref name="carrier"/>, they wait again when it fails before it was sent (<see cref="RequeueUnsent"/>).</summary>
	internal string WithPending(string sql, DbCommand? carrier = null)
	{
		_carrier = null;
		if (_pending.Count == 0)
		{
			return sql;
		}

		var text = new Text.StringBuilder();
		foreach ((string savepoint, bool release) in _pending)
		{
			_ = text.Append(release ? "RELEASE SAVEPOINT " : "SAVEPOINT ").Append(savepoint).Append("; ");
		}

		if (carrier is not null)
		{
			_carried = [.. _pending];
			_carrier = carrier;
		}

		_pending.Clear();
		return text.Append(sql).ToString();
	}

	/// <summary>Puts back the savepoint statements <paramref name="command"/> carried: it failed before it was sent, so
	/// they never ran and the next command sends them.</summary>
	internal void RequeueUnsent(DbCommand command)
	{
		if (ReferenceEquals(_carrier, command))
		{
			_pending.InsertRange(0, _carried);
			_carrier = null;
			_carried = [];
		}
	}

	/// <summary>Releases a deferred savepoint: one not set yet ends with nothing sent (with what was opened after it);
	/// one already set is released by the next command.</summary>
	internal void DeferRelease(string savepoint)
	{
		int index = _pending.IndexOf((savepoint, false));
		if (index >= 0)
		{
			_pending.RemoveRange(index, _pending.Count - index);
			return;
		}

		_pending.Add((savepoint, true));
	}

	/// <summary>Prepares the rollback to a deferred savepoint: <see langword="true"/> when it was never set, so nothing ran
	/// since and nothing is sent. Otherwise every statement waiting came after it and is undone with it.</summary>
	internal bool DropForRollback(string savepoint)
	{
		int index = _pending.IndexOf((savepoint, false));
		if (index >= 0)
		{
			_pending.RemoveRange(index, _pending.Count - index);
			return true;
		}

		_pending.Clear();
		return false;
	}

	/// <inheritdoc/>
	[Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "The text is built by an IDataSqlBuilder, which binds every value as a parameter.")]
	public DbCommand CreateCommand(SqlQueryResult queryResult)
	{
		DbCommand command = NewCommand();
		try
		{
			command.CommandText = queryResult.Sql;
			queryResult.ApplyParameters(command, Dialect);
			command.CommandText = WithPending(queryResult.Sql, command);
		}
		catch
		{
			// A parameter that cannot be bound fails the call before the command is handed out: it is released here.
			command.Dispose();
			throw;
		}

		return command;
	}

	/// <inheritdoc />
	public void Dispose()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;

		// Dispose the current transaction first
		if (_currentTransaction is IDisposable disposableTransaction)
		{
			disposableTransaction.Dispose();
		}

		_currentTransaction = null;
		_connection.Dispose();
		_openLock.Dispose();
	}

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;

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
		_openLock.Dispose();
	}

	private void ThrowIfDisposed()
	{
		ObjectDisposedException.ThrowIf(_isDisposed, this);
	}

	/// <summary>
	/// Returns a handle of the ambient transaction, enlisting the connection first when it was opened outside it (a
	/// connection enlists only when it opens): otherwise its commands would run outside the transaction.
	/// </summary>
	private AmbientTransactionParticipant JoinAmbient(Transactions.Transaction ambient)
	{
		if (!ambient.Equals(_enlistedIn))
		{
			_connection.EnlistTransaction(ambient);
			_enlistedIn = ambient;
		}

		return new AmbientTransactionParticipant(ambient, TransactionLogger);
	}

	/// <summary>
	/// Returns a participant of the active transaction, or <see langword="null"/> when none is active. A running
	/// transaction cannot change its isolation level, so asking for a different one throws.
	/// </summary>
	private DataTransactionParticipant? TryJoin(IsolationLevel isolationLevel)
	{
		if (_currentTransaction is not { IsCompleted: false } outer)
		{
			return null;
		}

		if (isolationLevel is not IsolationLevel.Unspecified && isolationLevel != outer.IsolationLevel)
		{
			throw new InvalidOperationException(
				$"The active transaction runs at {outer.IsolationLevel}; a transaction joining it cannot ask for {isolationLevel}.");
		}

		return new DataTransactionParticipant(outer);
	}

	private void OnTransactionCompleted()
	{
		// Clear the current transaction reference when it's completed so a new one can be started in
		// the same scope — and dispose the completed one on the way out, so the DbTransaction is released
		// at completion even when the caller did not write 'await using'.
		DataTransaction? completed = _currentTransaction;
		_currentTransaction = null;
		_pending.Clear();
		_carrier = null;
		_carried = [];

		completed?.Dispose();

		// Outside a running operation, the transaction's end is the connection's last use for now.
		ReleaseIfIdle();
	}

	/// <summary>
	/// Whether <paramref name="connectionString"/> enables <c>MultipleActiveResultSets</c> (SQL Server's MARS): the connection
	/// then runs nested reads, and the scope does not refuse overlapping operations. A connection string
	/// <see cref="DbConnectionStringBuilder"/> cannot read does not enable it.
	/// </summary>
	internal static bool AllowsOverlap(string? connectionString)
	{
		if (string.IsNullOrEmpty(connectionString))
		{
			return false;
		}

		var builder = new DbConnectionStringBuilder();
		try
		{
			builder.ConnectionString = connectionString;
		}
		catch (ArgumentException)
		{
			// A provider-specific syntax the generic reader refuses: building the scope must not fail on it.
			return false;
		}

		return (builder.TryGetValue("MultipleActiveResultSets", out object? value)
				|| builder.TryGetValue("Multiple Active Result Sets", out value))
			&& value is string text
			&& (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text.Equals("yes", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Whether a command run now is retried on a transient failure: retries are on and no transaction is active, neither the
	/// scope's nor an ambient one the connection takes part in or will enlist in when it opens.
	/// </summary>
	internal bool RetriesCommands =>
		_options.Retry is { Enabled: true, MaxRetries: > 0 } && !HasActiveTransaction && Transactions.Transaction.Current is null;

	/// <summary>
	/// Whether <paramref name="exception"/> is a failure of the scope's database that running the work again can cure: for a
	/// read (or a whole transaction) any transient failure, for a write only one that guarantees the statement had no effect.
	/// </summary>
	internal bool IsTransient(Exception exception, bool isRead) =>
		exception is DbException failure && (isRead ? _definition.IsTransient(failure) : _definition.IsTransientWithoutEffect(failure));

	/// <summary>
	/// Decides retry <paramref name="retry"/> (1 for the first) of work that failed with <paramref name="exception"/>: when
	/// the failure is transient for that work (<see cref="IsTransient(Exception, bool)"/>) and retries remain, waits the
	/// back-off on the options' clock and returns <see langword="true"/>.
	/// </summary>
	internal async ValueTask<bool> WaitBeforeRetryAsync(Exception exception, int retry, bool isRead, CancellationToken cancellationToken)
	{
		DataRetryOptions retries = _options.Retry;
		if (!retries.Enabled || retry > retries.MaxRetries || !IsTransient(exception, isRead))
		{
			return false;
		}

		TimeSpan delay = retries.Delay(retry);
		if (delay > TimeSpan.Zero)
		{
			await Task.Delay(delay, _options.TimeProvider, cancellationToken).ConfigureAwait(false);
		}

		return true;
	}

	/// <summary>
	/// Starts one operation (a repository command, from its execution to its reader's closing): a second one started before
	/// the first ends throws, since a connection runs one command at a time — unless the connection string enables
	/// <c>MultipleActiveResultSets</c>.
	/// </summary>
	/// <exception cref="InvalidOperationException">An operation is running on the scope.</exception>
	internal void EnterOperation()
	{
		ThrowIfDisposed();
		if (Interlocked.Increment(ref _operations) > 1 && !_allowsOverlap)
		{
			_ = Interlocked.Decrement(ref _operations);
			throw new InvalidOperationException(
				"The scope is in use by another operation: its connection runs one command at a time. Finish reading the " +
				"previous query (or dispose its DataResultSets, or the QueryPagedAsync sequence whose pagination was read: " +
				"its reader stays open for the enumeration) before the next one, and give each concurrent task its own scope.");
		}
	}

	/// <summary>
	/// Ends the operation. With <see cref="DataConnectionRelease.AfterCommand"/>, a connection the scope opened goes back to
	/// the pool when it was the last operation running, no transaction is active and no savepoint statement waits.
	/// </summary>
	internal ValueTask ExitOperationAsync() =>
		Interlocked.Decrement(ref _operations) == 0 ? ReleaseIfIdleAsync() : ValueTask.CompletedTask;

	/// <summary>Whether the connection goes back to the pool now (see <see cref="ExitOperationAsync"/>).</summary>
	private bool CanRelease() =>
		_options.ConnectionRelease == DataConnectionRelease.AfterCommand
		&& !_keepsOpen
		&& _openedHere
		&& !_isDisposed
		&& Volatile.Read(ref _operations) == 0
		&& _pending.Count == 0
		&& !HasActiveTransaction
		&& _connection.State is ConnectionState.Open;

	// Closed under the open lock with the conditions checked again: an operation that started meanwhile keeps it.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Returning the connection to the pool must not replace the outcome of the command that ran.")]
	private async ValueTask ReleaseIfIdleAsync()
	{
		if (!CanRelease())
		{
			return;
		}

		try
		{
			await _openLock.WaitAsync().ConfigureAwait(false);
			try
			{
				if (CanRelease())
				{
					await _connection.CloseAsync().ConfigureAwait(false);
				}
			}
			finally
			{
				_openLock.Release();
			}
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Returning the connection to the pool failed: {exception}");
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Returning the connection to the pool must not replace the outcome of the transaction that ended.")]
	private void ReleaseIfIdle()
	{
		if (!CanRelease())
		{
			return;
		}

		try
		{
			_openLock.Wait();
			try
			{
				if (CanRelease())
				{
					_connection.Close();
				}
			}
			finally
			{
				_openLock.Release();
			}
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Returning the connection to the pool failed: {exception}");
		}
	}
}
