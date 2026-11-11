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
			Exception transient;
			IDataTransaction transaction = await unitOfWork.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
			await using (transaction.ConfigureAwait(false))
			{
				try
				{
					TResult result = await operation(state, cancellationToken).ConfigureAwait(false);
					await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
					return result;
				}
				catch (Exception exception) when (retrying is not null
					&& exception is not DataCommitOutcomeUnknownException
					&& retrying.IsTransient(exception, isRead: true))
				{
					// Disposed at the end of the block, the transaction rolls back before the delay. A commit the database did not
					// confirm (DataCommitOutcomeUnknownException) is never run again.
					transient = exception;
				}
			}

			if (!await retrying!.WaitBeforeRetryAsync(transient, attempt, isRead: true, cancellationToken).ConfigureAwait(false))
			{
				ExceptionDispatchInfo.Throw(transient);
			}
		}
	}
}
