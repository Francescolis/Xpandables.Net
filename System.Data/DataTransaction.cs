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
/// Wraps a <see cref="DbTransaction"/> with explicit states: active, committed, rolled back or ended with an unknown commit
/// outcome, and rollback-only once an inner (joined) transaction rolled back.
/// </summary>
/// <remarks>
/// <para>A transaction begun on a scope that already has one joins it (<see cref="IDataConnectionScope.BeginTransactionAsync"/>):
/// the inner handle's commit does nothing, and its rollback — or its disposal without a commit — marks this transaction
/// rollback-only, so its commit rolls back and throws instead of committing work an inner part refused. Disposing an
/// active transaction rolls it back.</para>
/// <para>The commit is never cancelled by the caller's token: cancelled once sent, its outcome would be unknown. When the
/// provider's commit fails, <see cref="DataCommitOutcomeUnknownException"/> is thrown and no callback runs; the library
/// does not roll it back: the provider transaction is disposed, which on some providers aborts what the server still holds
/// open. Once the commit succeeded, a failure while completing (disposing the provider transaction, releasing the
/// connection) is traced, never thrown: the commit is durable.</para>
/// </remarks>
/// <param name="transaction">The provider transaction.</param>
/// <param name="onCompleted">Called once the transaction commits, rolls back or ends with an unknown outcome.</param>
/// <param name="logger">Logs the failures of the callbacks run after the commit; <see langword="null"/> traces them.</param>
public sealed partial class DataTransaction(DbTransaction transaction, Action? onCompleted = null, ILogger? logger = null) : IDataTransaction
{
	private enum State
	{
		Active,
		Committed,
		RolledBack,
		OutcomeUnknown,
	}

	private readonly DbTransaction _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
	private readonly Action? _onCompleted = onCompleted;
	private readonly ILogger? _logger = logger;
	private State _state;
	private bool _isDisposed;
	private List<Func<CancellationToken, ValueTask>>? _committedCallbacks;

	/// <inheritdoc />
	public DbTransaction DbTransaction => _transaction;

	/// <inheritdoc />
	public IsolationLevel IsolationLevel => _transaction.IsolationLevel;

	/// <inheritdoc />
	public bool IsCompleted => _state is not State.Active;

	/// <inheritdoc />
	public bool IsCommitted => _state is State.Committed;

	/// <inheritdoc />
	public bool IsRolledBack => _state is State.RolledBack;

	/// <summary>
	/// Gets whether an inner transaction that joined this one rolled back: committing it will roll back and throw.
	/// </summary>
	public bool IsRollbackOnly { get; private set; }

	/// <summary>Gets the dialect reported on the commit and rollback spans (<c>db.system.name</c>); set by the scope.</summary>
	internal SqlDialect? Dialect { get; init; }

	/// <summary>How the completed transaction ended, for the messages of the handles joined to it.</summary>
	internal string Outcome => _state switch
	{
		State.Committed => "committed",
		State.RolledBack => "rolled back",
		_ => "ended with an unknown commit outcome",
	};

	/// <summary>Marks the transaction rollback-only: an inner transaction that joined it rolled back.</summary>
	internal void MarkRollbackOnly() => IsRollbackOnly = true;

	/// <summary>Restores the rollback-only mark a savepoint saw when it was set: rolling back to it undoes the inner
	/// transactions that rolled back after it.</summary>
	internal void RestoreRollbackOnly(bool rollbackOnly) => IsRollbackOnly = rollbackOnly;

	/// <inheritdoc />
	public void OnCommitted(Action callback)
	{
		ArgumentNullException.ThrowIfNull(callback);
		OnCommitted(Wrap(callback));
	}

	/// <inheritdoc />
	public void OnCommitted(Func<CancellationToken, ValueTask> callback)
	{
		ArgumentNullException.ThrowIfNull(callback);
		switch (_state)
		{
			case State.Committed:
				RunCommitted([callback], _logger);
				break;
			case State.RolledBack:
				throw new InvalidOperationException("The transaction has been rolled back: its work will not be committed.");
			case State.OutcomeUnknown:
				throw new InvalidOperationException("The transaction's commit has an unknown outcome: its callbacks do not run.");
			default:
				(_committedCallbacks ??= []).Add(callback);
				break;
		}
	}

	/// <summary>Gets how many callbacks are registered: a savepoint set now undoes those registered after it.</summary>
	internal int CallbackMark => _committedCallbacks?.Count ?? 0;

	/// <summary>Drops the callbacks registered after <paramref name="mark"/>: their work was rolled back to a savepoint.</summary>
	internal void DropCallbacksFrom(int mark)
	{
		if (_committedCallbacks is { } callbacks && callbacks.Count > mark)
		{
			callbacks.RemoveRange(mark, callbacks.Count - mark);
		}
	}

	/// <summary>A synchronous callback as an asynchronous one.</summary>
	internal static Func<CancellationToken, ValueTask> Wrap(Action callback) => _ =>
	{
		callback();
		return ValueTask.CompletedTask;
	};

	/// <summary>Runs the callbacks of a committed transaction in order, waiting for each: a failure is logged, never thrown.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The transaction is committed: a failing callback must not report the commit as failed.")]
	internal static void RunCommitted(IReadOnlyList<Func<CancellationToken, ValueTask>> callbacks, ILogger? logger)
	{
		foreach (Func<CancellationToken, ValueTask> callback in callbacks)
		{
			try
			{
				ValueTask pending = callback(CancellationToken.None);
				if (pending.IsCompletedSuccessfully)
				{
					pending.GetAwaiter().GetResult();
				}
				else
				{
					pending.AsTask().GetAwaiter().GetResult();
				}
			}
			catch (Exception exception)
			{
				ReportCallbackFailure(logger, exception);
			}
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The transaction is committed: a failing callback must not report the commit as failed.")]
	private static async ValueTask RunCommittedAsync(
		IReadOnlyList<Func<CancellationToken, ValueTask>> callbacks,
		ILogger? logger,
		CancellationToken cancellationToken)
	{
		foreach (Func<CancellationToken, ValueTask> callback in callbacks)
		{
			try
			{
				await callback(cancellationToken).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				ReportCallbackFailure(logger, exception);
			}
		}
	}

	private static void ReportCallbackFailure(ILogger? logger, Exception exception)
	{
		if (logger is null)
		{
			Diagnostics.Trace.TraceError($"A callback run after the commit failed; the transaction is committed: {exception}");
		}
		else
		{
			LogCallbackFailed(logger, exception);
		}
	}

	[LoggerMessage(EventId = 30, Level = LogLevel.Error, Message = "A callback run after the commit failed; the transaction is committed.")]
	private static partial void LogCallbackFailed(ILogger logger, Exception exception);

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The transaction is completed, or rollback-only (it is rolled back
	/// before the exception is thrown).</exception>
	/// <exception cref="DataCommitOutcomeUnknownException">The provider's commit failed: the outcome is unknown.</exception>
	public async Task CommitAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		if (IsRollbackOnly)
		{
			try
			{
				await RollbackAsync(CancellationToken.None).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				// The refusal is the reason; the failed rollback is its consequence.
				throw new InvalidOperationException(RolledBackByInner().Message, exception);
			}

			throw RolledBackByInner();
		}

		Diagnostics.Activity? span = DataTelemetry.StartTransaction("COMMIT", Dialect);
		try
		{
			// The caller's token is not passed: a commit cancelled once sent would have an unknown outcome.
			await _transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			DataTelemetry.EndTransaction(span, exception);
			throw EndWithUnknownOutcome(exception);
		}

		DataTelemetry.EndTransaction(span, failure: null);

		List<Func<CancellationToken, ValueTask>>? callbacks = TakeCallbacks();
		// Released before the callbacks run, so a callback may begin the next transaction. The commit is durable: a failed
		// release is traced, never thrown (a caller would retry committed work), and the callbacks still run.
		CompleteAfterCommit(State.Committed);
		if (callbacks is not null)
		{
			await RunCommittedAsync(callbacks, _logger, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The transaction is completed, or rollback-only (it is rolled back
	/// before the exception is thrown).</exception>
	/// <exception cref="DataCommitOutcomeUnknownException">The provider's commit failed: the outcome is unknown.</exception>
	public void Commit()
	{
		ThrowIfCompleted();
		if (IsRollbackOnly)
		{
			try
			{
				Rollback();
			}
			catch (Exception exception)
			{
				// The refusal is the reason; the failed rollback is its consequence.
				throw new InvalidOperationException(RolledBackByInner().Message, exception);
			}

			throw RolledBackByInner();
		}

		Diagnostics.Activity? span = DataTelemetry.StartTransaction("COMMIT", Dialect);
		try
		{
			_transaction.Commit();
		}
		catch (Exception exception)
		{
			DataTelemetry.EndTransaction(span, exception);
			throw EndWithUnknownOutcome(exception);
		}

		DataTelemetry.EndTransaction(span, failure: null);

		List<Func<CancellationToken, ValueTask>>? callbacks = TakeCallbacks();
		CompleteAfterCommit(State.Committed);
		if (callbacks is not null)
		{
			RunCommitted(callbacks, _logger);
		}
	}

	/// <inheritdoc />
	public async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		Diagnostics.Activity? span = DataTelemetry.StartTransaction("ROLLBACK", Dialect);
		try
		{
			await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			DataTelemetry.EndTransaction(span, exception);
			throw;
		}

		DataTelemetry.EndTransaction(span, failure: null);
		_committedCallbacks = null;
		Complete(State.RolledBack);
	}

	/// <inheritdoc />
	public void Rollback()
	{
		ThrowIfCompleted();
		Diagnostics.Activity? span = DataTelemetry.StartTransaction("ROLLBACK", Dialect);
		try
		{
			_transaction.Rollback();
		}
		catch (Exception exception)
		{
			DataTelemetry.EndTransaction(span, exception);
			throw;
		}

		DataTelemetry.EndTransaction(span, failure: null);
		_committedCallbacks = null;
		Complete(State.RolledBack);
	}

	/// <inheritdoc />
#pragma warning disable CA1031 // A rollback failing during disposal cannot be acted upon; cleanup must complete.
	public void Dispose()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;
		if (!IsCompleted)
		{
			Diagnostics.Activity? span = DataTelemetry.StartTransaction("ROLLBACK", Dialect);
			try
			{
				try
				{
					_transaction.Rollback();
					DataTelemetry.EndTransaction(span, failure: null);
				}
				catch (Exception exception)
				{
					DataTelemetry.EndTransaction(span, exception);
					throw;
				}
				finally
				{
					// Rolled back even when the rollback failed: the provider discards the work when disposed.
					_committedCallbacks = null;
					Complete(State.RolledBack);
				}
			}
			catch (Exception)
			{
				// The transaction may already be unusable; disposal still releases it.
			}
		}

		_transaction.Dispose();
	}

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;
		if (!IsCompleted)
		{
			Diagnostics.Activity? span = DataTelemetry.StartTransaction("ROLLBACK", Dialect);
			try
			{
				try
				{
					await _transaction.RollbackAsync().ConfigureAwait(false);
					DataTelemetry.EndTransaction(span, failure: null);
				}
				catch (Exception exception)
				{
					DataTelemetry.EndTransaction(span, exception);
					throw;
				}
				finally
				{
					// Rolled back even when the rollback failed: the provider discards the work when disposed.
					_committedCallbacks = null;
					Complete(State.RolledBack);
				}
			}
			catch (Exception)
			{
				// The transaction may already be unusable; disposal still releases it.
			}
		}

		await _transaction.DisposeAsync().ConfigureAwait(false);
	}
#pragma warning restore CA1031

	private static InvalidOperationException RolledBackByInner() =>
		new("The transaction was rolled back because an inner transaction rolled back.");

	private void ThrowIfCompleted()
	{
		// The state first: a completed transaction is disposed by its scope, and "already committed" is the useful answer.
		if (IsCompleted)
		{
			throw new InvalidOperationException(_state is State.OutcomeUnknown
				? "The transaction's commit has an unknown outcome: it cannot be committed or rolled back again."
				: $"The transaction has already been {(IsCommitted ? "committed" : "rolled back")}. A completed transaction cannot be committed or rolled back again.");
		}

		ObjectDisposedException.ThrowIf(_isDisposed, this);
	}

	/// <summary>Ends the transaction whose commit failed and returns the exception to throw: the unknown outcome is what the
	/// caller must see (a retry must never run the work again), even when releasing the transaction fails.</summary>
	private DataCommitOutcomeUnknownException EndWithUnknownOutcome(Exception failure)
	{
		_committedCallbacks = null;
		CompleteAfterCommit(State.OutcomeUnknown);
		return new DataCommitOutcomeUnknownException(DataCommitOutcomeUnknownException.DefaultMessage, failure);
	}

	/// <summary>Completes a transaction whose commit was sent: releasing it (the scope's <c>onCompleted</c>) may fail, but
	/// the commit decided the outcome, so the failure is traced and never thrown.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "After the commit was sent, a failed release must not be reported as a failed commit; it is traced.")]
	private void CompleteAfterCommit(State state)
	{
		try
		{
			Complete(state);
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Releasing a transaction once its commit was sent failed: {exception}");
		}
	}

	private List<Func<CancellationToken, ValueTask>>? TakeCallbacks()
	{
		List<Func<CancellationToken, ValueTask>>? callbacks = _committedCallbacks;
		_committedCallbacks = null;
		return callbacks;
	}

	private void Complete(State state)
	{
		_state = state;
		_onCompleted?.Invoke();
	}
}
