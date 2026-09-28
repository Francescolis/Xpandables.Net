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
/// transaction can still commit; committing it releases it. Disposing it without either rolls it back.
/// </summary>
internal sealed class DataSavepoint(DbTransaction transaction, string name) : IDataTransaction
{
	private bool _isCommitted;
	private bool _isRolledBack;

	public DbTransaction DbTransaction => transaction;

	public IsolationLevel IsolationLevel => transaction.IsolationLevel;

	public bool IsCompleted => _isCommitted || _isRolledBack;

	public bool IsCommitted => _isCommitted;

	public bool IsRolledBack => _isRolledBack;

	public async Task CommitAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		await transaction.ReleaseAsync(name, cancellationToken).ConfigureAwait(false);
		_isCommitted = true;
	}

	public void Commit()
	{
		ThrowIfCompleted();
		transaction.Release(name);
		_isCommitted = true;
	}

	public async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfCompleted();
		await transaction.RollbackAsync(name, cancellationToken).ConfigureAwait(false);
		_isRolledBack = true;
	}

	public void Rollback()
	{
		ThrowIfCompleted();
		transaction.Rollback(name);
		_isRolledBack = true;
	}

	public void Dispose()
	{
		if (!IsCompleted)
		{
			Rollback();
		}
	}

	public async ValueTask DisposeAsync()
	{
		if (!IsCompleted)
		{
			await RollbackAsync(CancellationToken.None).ConfigureAwait(false);
		}
	}

	private void ThrowIfCompleted()
	{
		if (IsCompleted)
		{
			throw new InvalidOperationException(
				$"The savepoint '{name}' has already been {(_isCommitted ? "released" : "rolled back")}.");
		}
	}
}
