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
using System.Runtime.ExceptionServices;

namespace System.Data;

/// <summary>Runs work in a transaction, again in a new one after a transient failure (<see cref="IDataUnitOfWork.ExecuteInTransactionAsync"/>).</summary>
internal static class DataTransactionRunner
{
	public static async Task<TResult> RunAsync<TState, TResult>(
		IDataUnitOfWork unitOfWork,
		TState state,
		Func<TState, CancellationToken, ValueTask<TResult>> operation,
		IsolationLevel isolationLevel,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(operation);

		// Inside the caller's transaction, or an ambient one the connection takes part in, the work is a part of it: running
		// this part again would not undo the rest.
		DataConnectionScope? retrying = unitOfWork.HasActiveTransaction || Transactions.Transaction.Current is not null
			? null
			: unitOfWork.ConnectionScope as DataConnectionScope;
		for (int attempt = 1; ; attempt++)
		{
			// A transient failure while beginning (the reconnect after a lost connection refused) is retried as one of the work.
			Exception? transient = null;
			IDataTransaction? transaction = null;
			try
			{
				transaction = await unitOfWork.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
			}
			catch (Exception exception) when (IsRetried(retrying, exception))
			{
				transient = exception;
			}

			if (transaction is not null)
			{
				await using (transaction.ConfigureAwait(false))
				{
					try
					{
						TResult result = await operation(state, cancellationToken).ConfigureAwait(false);
						await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
						return result;
					}
					catch (Exception exception) when (IsRetried(retrying, exception))
					{
						// Disposed at the end of the block, the transaction rolls back before the delay.
						transient = exception;
					}
				}
			}

			if (!await retrying!.WaitBeforeRetryAsync(transient!, attempt, isRead: true, cancellationToken).ConfigureAwait(false))
			{
				ExceptionDispatchInfo.Throw(transient!);
			}
		}
	}

	/// <summary>
	/// Whether a failure of an attempt may run the work again: outside a transaction of the caller's, any transient failure —
	/// the server rolls the transaction back, whatever ran inside it — but never a commit the database did not confirm
	/// (<see cref="DataCommitOutcomeUnknownException"/>).
	/// </summary>
	private static bool IsRetried(DataConnectionScope? retrying, Exception exception) =>
		retrying is not null && exception is not DataCommitOutcomeUnknownException && retrying.IsTransient(exception, isRead: true);
}
