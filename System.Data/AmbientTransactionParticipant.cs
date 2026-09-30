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
/// The transaction handle returned while an ambient <see cref="Transactions.Transaction"/> is active: the connection is
/// enlisted in it, so there is no local <see cref="Common.DbTransaction"/>. Committing does nothing — the ambient scope
/// completes the transaction — and rolling back rolls the ambient transaction back.
/// </summary>
internal sealed class AmbientTransactionParticipant(Transactions.Transaction ambient) : IDataTransaction
{
	private bool _isCommitted;
	private bool _isRolledBack;

	public DbTransaction DbTransaction => throw new InvalidOperationException(
		"The connection is enlisted in an ambient System.Transactions transaction: there is no local DbTransaction.");

	public IsolationLevel IsolationLevel => ambient.IsolationLevel switch
	{
		Transactions.IsolationLevel.Serializable => IsolationLevel.Serializable,
		Transactions.IsolationLevel.RepeatableRead => IsolationLevel.RepeatableRead,
		Transactions.IsolationLevel.ReadCommitted => IsolationLevel.ReadCommitted,
		Transactions.IsolationLevel.ReadUncommitted => IsolationLevel.ReadUncommitted,
		Transactions.IsolationLevel.Snapshot => IsolationLevel.Snapshot,
		Transactions.IsolationLevel.Chaos => IsolationLevel.Chaos,
		_ => IsolationLevel.Unspecified
	};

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
		ambient.Rollback();
		_isRolledBack = true;
	}

	/// <summary>
	/// Disposed without a commit, the handle refuses the work like a rolled-back participant: it aborts the ambient
	/// transaction, so <c>TransactionScope.Complete()</c> cannot commit it (disposing the scope then throws
	/// <see cref="Transactions.TransactionAbortedException"/>).
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "Disposal must not throw; a failed abort is traced.")]
	public void Dispose()
	{
		if (IsCompleted)
		{
			return;
		}

		_isRolledBack = true;
		try
		{
			ambient.Rollback();
		}
		catch (Exception exception)
		{
			Diagnostics.Trace.TraceWarning($"Aborting the ambient transaction on disposal failed: {exception}");
		}
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	// The ambient transaction reports its outcome once its scope completes (at once when it already has); a distributed
	// transaction may report it on another thread.
	public void OnCommitted(Action callback)
	{
		ArgumentNullException.ThrowIfNull(callback);
		if (_isRolledBack)
		{
			throw new InvalidOperationException("The transaction has been rolled back: its work will not be committed.");
		}

		ambient.TransactionCompleted += (_, e) =>
		{
			if (e.Transaction?.TransactionInformation.Status is Transactions.TransactionStatus.Committed)
			{
				DataTransaction.RunCommitted(callback);
			}
		};
	}

	private void ThrowIfCompleted()
	{
		if (IsCompleted)
		{
			throw new InvalidOperationException(
				$"The transaction has already been {(_isCommitted ? "committed" : "rolled back")}.");
		}
	}
}
