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
/// Wraps a <see cref="DbTransaction"/> with explicit states: active, committed or rolled back, and rollback-only once
/// an inner (joined) transaction rolled back.
/// </summary>
/// <remarks>
/// A transaction begun on a scope that already has one joins it (<see cref="IDataConnectionScope.BeginTransactionAsync"/>):
/// the inner handle's commit does nothing, and its rollback — or its disposal without a commit — marks this transaction
/// rollback-only, so its commit rolls back and throws instead of committing work an inner part refused. Disposing an
/// active transaction rolls it back.
/// </remarks>
/// <param name="transaction">The provider transaction.</param>
/// <param name="onCompleted">Called once the transaction commits or rolls back.</param>
public sealed class DataTransaction(DbTransaction transaction, Action? onCompleted = null) : IDataTransaction
{
	private enum State
	{
		Active,
		Committed,
		RolledBack,
	}

	private readonly DbTransaction _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
	private readonly Action? _onCompleted = onCompleted;
	private State _state;
	private bool _isDisposed;
	private List<Action>? _committedCallbacks;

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

	/// <summary>Marks the transaction rollback-only: an inner transaction that joined it rolled back.</summary>
	internal void MarkRollbackOnly() => IsRollbackOnly = true;

	/// <summary>Restores the rollback-only mark a savepoint saw when it was set: rolling back to it undoes the inner
	/// transactions that rolled back after it.</summary>
	internal void RestoreRollbackOnly(bool rollbackOnly) => IsRollbackOnly = rollbackOnly;

	/// <inheritdoc />
	public void OnCommitted(Action callback)
	{
		ArgumentNullException.ThrowIfNull(callback);

		switch (_state)
		{
			case State.Committed:
				RunCommitted(callback);
				break;
			case State.RolledBack:
				throw new InvalidOperationException("The transaction has been rolled back: its work will not be committed.");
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

	/// <summary>Runs a callback of a committed transaction: its failure is traced, never thrown to the committer.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The transaction is committed: a failing callback must not report the commit as failed.")]
	internal static void RunCommitted(Action callback)
	{
		try
		{
			callback();
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"A callback run after the commit failed: {exception}");
		}
	}

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The transaction is completed, or rollback-only (it is rolled back
	/// before the exception is thrown).</exception>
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

		await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
		Complete(State.Committed);
	}

	/// <inheritdoc />
	/// <exception cref="InvalidOperationException">The transaction is completed, or rollback-only (it is rolled back
	/// before the exception is thrown).</exception>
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

		_transaction.Commit();
		Complete(State.Committed);
	}

	/// <inheritdoc />
	public async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
		Complete(State.RolledBack);
	}

	/// <inheritdoc />
	public void Rollback()
	{
		ThrowIfCompleted();
		_transaction.Rollback();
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
			try
			{
				try
				{
					_transaction.Rollback();
				}
				finally
				{
					// Rolled back even when the rollback failed: the provider discards the work when disposed.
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
			try
			{
				try
				{
					await _transaction.RollbackAsync().ConfigureAwait(false);
				}
				finally
				{
					// Rolled back even when the rollback failed: the provider discards the work when disposed.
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
			throw new InvalidOperationException(
				$"The transaction has already been {(IsCommitted ? "committed" : "rolled back")}. A completed transaction cannot be committed or rolled back again.");
		}

		ObjectDisposedException.ThrowIf(_isDisposed, this);
	}

	private void Complete(State state)
	{
		_state = state;
		try
		{
			_onCompleted?.Invoke();
		}
		finally
		{
			// After the scope released the transaction, so a callback may begin the next one; and even when releasing it
			// failed, since the commit itself is durable.
			List<Action>? callbacks = _committedCallbacks;
			_committedCallbacks = null;
			if (state is State.Committed && callbacks is not null)
			{
				foreach (Action callback in callbacks)
				{
					RunCommitted(callback);
				}
			}
		}
	}
}
