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
/// A savepoint in an active transaction: rolling it back undoes only the work done since it was set, and the
/// transaction can still commit; committing it releases it. Disposing it without either rolls it back — unless its
/// transaction already completed, which decided for it — and never throws.
/// </summary>
// With a deferring scope, the savepoint and its release are statements the scope sends with its next command.
internal sealed class DataSavepoint(DataTransaction owner, string name, DataConnectionScope? deferring = null) : IDataTransaction
{
	// The owner's callbacks registered after the savepoint was set belong to work its rollback undoes.
	private readonly int _callbackMark = owner.CallbackMark;

	// An inner transaction that rolls back after the savepoint marks the owner rollback-only; a rollback to the savepoint
	// undoes that inner transaction's work, so it undoes the mark too.
	private readonly bool _rollbackOnly = owner.IsRollbackOnly;
	private bool _isCommitted;
	private bool _isRolledBack;

	public DbTransaction DbTransaction => owner.DbTransaction;

	public IsolationLevel IsolationLevel => owner.IsolationLevel;

	public bool IsCompleted => _isCommitted || _isRolledBack;

	public bool IsCommitted => _isCommitted;

	public bool IsRolledBack => _isRolledBack;

	public async Task CommitAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		if (deferring is not null)
		{
			deferring.DeferRelease(name);
		}
		else
		{
			await owner.DbTransaction.ReleaseAsync(name, cancellationToken).ConfigureAwait(false);
		}

		_isCommitted = true;
	}

	public void Commit()
	{
		ThrowIfCompleted();
		if (deferring is not null)
		{
			deferring.DeferRelease(name);
		}
		else
		{
			owner.DbTransaction.Release(name);
		}

		_isCommitted = true;
	}

	public async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		if (deferring?.DropForRollback(name) is not true)
		{
			await owner.DbTransaction.RollbackAsync(name, cancellationToken).ConfigureAwait(false);
		}

		_isRolledBack = true;
		owner.DropCallbacksFrom(_callbackMark);
		owner.RestoreRollbackOnly(_rollbackOnly);
	}

	public void Rollback()
	{
		ThrowIfCompleted();
		if (deferring?.DropForRollback(name) is not true)
		{
			owner.DbTransaction.Rollback(name);
		}

		_isRolledBack = true;
		owner.DropCallbacksFrom(_callbackMark);
		owner.RestoreRollbackOnly(_rollbackOnly);
	}

	// The savepoint's work commits with its transaction (released or left open) unless a rollback to this savepoint, or
	// to an enclosing one, undoes it first: that rollback drops the callback from the owner.
	public void OnCommitted(Action callback)
	{
		ArgumentNullException.ThrowIfNull(callback);
		OnCommitted(DataTransaction.Wrap(callback));
	}

	public void OnCommitted(Func<CancellationToken, ValueTask> callback)
	{
		ArgumentNullException.ThrowIfNull(callback);
		if (_isRolledBack)
		{
			throw new InvalidOperationException($"The savepoint '{name}' has been rolled back: its work will not be committed.");
		}

		owner.OnCommitted(callback);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Disposal must not throw: it would hide the exception that is unwinding; a failed rollback is traced.")]
	public void Dispose()
	{
		if (IsCompleted || owner.IsCompleted)
		{
			return;
		}

		try
		{
			Rollback();
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Rolling back to the savepoint '{name}' on disposal failed: {exception}");
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Disposal must not throw: it would hide the exception that is unwinding; a failed rollback is traced.")]
	public async ValueTask DisposeAsync()
	{
		if (IsCompleted || owner.IsCompleted)
		{
			return;
		}

		try
		{
			await RollbackAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Rolling back to the savepoint '{name}' on disposal failed: {exception}");
		}
	}

	private void ThrowIfCompleted()
	{
		if (owner.IsCompleted)
		{
			throw new InvalidOperationException(
				$"The transaction of the savepoint '{name}' has already been {owner.Outcome}.");
		}

		if (IsCompleted)
		{
			throw new InvalidOperationException(
				$"The savepoint '{name}' has already been {(_isCommitted ? "released" : "rolled back")}.");
		}
	}
}
