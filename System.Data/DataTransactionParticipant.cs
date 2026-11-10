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
/// A transaction begun while another was active on the same scope: it joins the outer transaction. Its commit does
/// nothing — the outer transaction commits — and its rollback, or its disposal without a commit, marks the outer one
/// rollback-only.
/// </summary>
internal sealed class DataTransactionParticipant(DataTransaction outer) : IDataTransaction
{
	private bool _isCommitted;
	private bool _isRolledBack;

	public DbTransaction DbTransaction => outer.DbTransaction;

	public IsolationLevel IsolationLevel => outer.IsolationLevel;

	public bool IsCompleted => _isCommitted || _isRolledBack;

	public bool IsCommitted => _isCommitted;

	public bool IsRolledBack => _isRolledBack;

	public Task CommitAsync(CancellationToken cancellationToken = default)
	{
		Commit();
		return Task.CompletedTask;
	}

	public void Commit()
	{
		ThrowIfCompleted();
		_isCommitted = true;
	}

	public Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		Rollback();
		return Task.CompletedTask;
	}

	public void Rollback()
	{
		ThrowIfCompleted();
		if (outer.IsCompleted)
		{
			throw new InvalidOperationException(
				$"The outer transaction has already been {outer.Outcome}: the inner transaction cannot roll back.");
		}

		_isRolledBack = true;
		outer.MarkRollbackOnly();
	}

	public void Dispose()
	{
		// Once the outer transaction completed, it decided for this one.
		if (!IsCompleted && !outer.IsCompleted)
		{
			_isRolledBack = true;
			outer.MarkRollbackOnly();
		}
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	// The work commits with the outer transaction; a refusal here makes the outer one roll back, dropping the callback.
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
			throw new InvalidOperationException("The inner transaction has been rolled back: its work will not be committed.");
		}

		outer.OnCommitted(callback);
	}

	private void ThrowIfCompleted()
	{
		if (IsCompleted)
		{
			throw new InvalidOperationException(
				$"The inner transaction has already been {(_isCommitted ? "committed" : "rolled back")}.");
		}
	}
}
