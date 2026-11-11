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
using System.Data;
using System.Data.Common;
using System.Runtime.ExceptionServices;

using Microsoft.Extensions.Logging;

namespace System.Events.Data;

/// <summary>An insert the database refused.</summary>
/// <param name="Exception">The provider's exception.</param>
/// <param name="TransactionAborted">Whether the database rolled the whole transaction back with it: nothing can be read
/// in that transaction any more.</param>
internal sealed record InsertFailure(DbException Exception, bool TransactionAborted);

/// <summary>A failure a savepoint undid.</summary>
/// <param name="Exception">The failure.</param>
/// <param name="TransactionAborted">Whether the savepoint could not be rolled back because the database ended the whole
/// transaction with the failure.</param>
internal readonly record struct SavepointFailure(Exception Exception, bool TransactionAborted);

/// <summary>
/// Work undone alone when it fails — an insert whose unique key another writer may have taken, an optional snapshot —
/// and the rollback of a failed operation's transaction.
/// </summary>
internal static partial class Savepoints
{
	/// <summary>
	/// Inserts the entities and returns the provider exception instead of throwing it. Inside an active transaction the
	/// insert runs under a savepoint, so a constraint violation rolls back only the insert: the caller can still read
	/// (PostgreSQL refuses every statement of a transaction after an error) and the outer transaction can still commit.
	/// </summary>
	/// <remarks>When the database rolled the whole transaction back (a SQL Server snapshot conflict, or a constraint
	/// violation under <c>XACT_ABORT</c>), the savepoint cannot be rolled back: a lost race (see <see cref="LostRace"/>)
	/// is then returned with <see cref="InsertFailure.TransactionAborted"/>, and any other failure is rethrown as is (the
	/// rollback's failure is logged), so a retry still recognises it. On PostgreSQL inside an ambient System.Transactions
	/// transaction, which takes no savepoint, a lost race ends the transaction: it is returned with
	/// <see cref="InsertFailure.TransactionAborted"/> too.</remarks>
	/// <param name="unitOfWork">The unit of work whose transaction, if any, the insert runs in.</param>
	/// <param name="logger">Logs a savepoint that cannot be rolled back.</param>
	/// <param name="repository">The repository to insert with.</param>
	/// <param name="entities">The entities to insert.</param>
	/// <param name="sqlServerUniqueError">The SQL Server error the contested key raises (see
	/// <see cref="LostRace.IsReportedBy"/>).</param>
	/// <param name="cancellationToken">The token to observe.</param>
	/// <returns>The refused insert, or <see langword="null"/> when it succeeded.</returns>
	public static Task<InsertFailure?> TryInsertAsync<TEntity>(
		IDataUnitOfWork unitOfWork,
		ILogger logger,
		IDataRepository<TEntity> repository,
		IReadOnlyList<TEntity> entities,
		string sqlServerUniqueError,
		CancellationToken cancellationToken)
		where TEntity : class =>
		TryInsertAsync(unitOfWork, logger, token => repository.InsertAsync(entities, token), sqlServerUniqueError, cancellationToken);

	/// <summary>
	/// Runs <paramref name="insert"/> as <see cref="TryInsertAsync{TEntity}"/> runs an insert: under a savepoint inside an
	/// active transaction, returning the refused insert instead of throwing it.
	/// </summary>
	/// <param name="unitOfWork">The unit of work whose transaction, if any, the insert runs in.</param>
	/// <param name="logger">Logs a savepoint that cannot be rolled back.</param>
	/// <param name="insert">The insert.</param>
	/// <param name="sqlServerUniqueError">The SQL Server error the contested key raises.</param>
	/// <param name="cancellationToken">The token to observe.</param>
	/// <returns>The refused insert, or <see langword="null"/> when it succeeded.</returns>
	public static async Task<InsertFailure?> TryInsertAsync(
		IDataUnitOfWork unitOfWork,
		ILogger logger,
		Func<CancellationToken, Task> insert,
		string sqlServerUniqueError,
		CancellationToken cancellationToken) =>
		await TryRunAsync(
				unitOfWork,
				logger,
				insert,
				static (exception, _) => exception is DbException,
				exception => LostRace.IsReportedBy((DbException)exception, sqlServerUniqueError),
				cancellationToken)
			.ConfigureAwait(false) is { } failure
			? new InsertFailure((DbException)failure.Exception, failure.TransactionAborted)
			: null;

	/// <summary>
	/// Runs <paramref name="work"/> under a savepoint inside an active local transaction, so that a failure undoes only
	/// the work and the transaction goes on; outside one — no transaction, or an ambient System.Transactions one, which
	/// takes no savepoint — the work runs as is.
	/// </summary>
	/// <param name="unitOfWork">The unit of work whose transaction, if any, the work runs in.</param>
	/// <param name="logger">Logs a savepoint that cannot be rolled back.</param>
	/// <param name="work">The work.</param>
	/// <param name="isUndone">Whether a failure is undone and returned rather than thrown; its second argument says
	/// whether the work ran under a savepoint.</param>
	/// <param name="isAborted">When the savepoint cannot be rolled back (the database ended the whole transaction with
	/// the failure): whether the failure is returned, as aborted; otherwise the rollback's failure is logged and the
	/// work's own failure rethrown as is, so a retry still recognises it. On PostgreSQL inside an ambient transaction
	/// (no savepoint), whether the undone failure is returned as aborted.</param>
	/// <param name="cancellationToken">The token to observe.</param>
	/// <returns>The undone failure, or <see langword="null"/> when the work succeeded.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The caller's filter decides which failures are undone; a failing rollback must not hide the failure.")]
	public static async Task<SavepointFailure?> TryRunAsync(
		IDataUnitOfWork unitOfWork,
		ILogger logger,
		Func<CancellationToken, Task> work,
		Func<Exception, bool, bool> isUndone,
		Func<Exception, bool> isAborted,
		CancellationToken cancellationToken)
	{
		if (unitOfWork.CurrentTransaction is not { IsCompleted: false })
		{
			try
			{
				await work(cancellationToken).ConfigureAwait(false);
				return null;
			}
			catch (Exception exception) when (isUndone(exception, false))
			{
				// PostgreSQL ends a transaction at its first error: in an ambient System.Transactions transaction, which
				// takes no savepoint, nothing can be read in it after the failure.
				bool aborted = isAborted(exception)
					&& unitOfWork.ConnectionScope.HasActiveTransaction
					&& unitOfWork.ConnectionScope.Definition.Dialect == SqlDialect.PostgreSql;
				return new SavepointFailure(exception, aborted);
			}
		}

		IDataTransaction savepoint = await unitOfWork.ConnectionScope
			.BeginSavepointAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);
		await using (savepoint.ConfigureAwait(false))
		{
			try
			{
				await work(cancellationToken).ConfigureAwait(false);
				await savepoint.CommitAsync(cancellationToken).ConfigureAwait(false);
				return null;
			}
			catch (Exception exception) when (isUndone(exception, true))
			{
				try
				{
					await savepoint.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				}
				catch (Exception rollbackFailure)
				{
					if (isAborted(exception))
					{
						return new SavepointFailure(exception, TransactionAborted: true);
					}

					LogSavepointRollbackFailed(logger, rollbackFailure);
					ExceptionDispatchInfo.Throw(exception);
				}

				return new SavepointFailure(exception, TransactionAborted: false);
			}
		}
	}

	/// <summary>
	/// Rolls back a failed operation's transaction without letting a failing rollback replace the failure: the caller
	/// rethrows the original exception. A transaction the database already ended (a deadlock victim, <c>XACT_ABORT</c>, a
	/// SNAPSHOT conflict) had nothing left to undo, and its failing rollback is not reported; any other is logged.
	/// </summary>
	/// <param name="transaction">The failed operation's transaction.</param>
	/// <param name="logFailure">Logs a rollback that failed.</param>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "The original failure is rethrown by the caller; a failing rollback must not hide it.")]
	public static async Task RollbackKeepingTheFailureAsync(IDataTransaction transaction, Action<Exception> logFailure)
	{
		// A commit whose outcome is unknown (DataCommitOutcomeUnknownException) completed the transaction: nothing is rolled
		// back after it.
		if (transaction.IsCompleted)
		{
			return;
		}

		try
		{
			await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception rollbackFailure)
		{
			if (!EndedByTheDatabase(transaction))
			{
				logFailure(rollbackFailure);
			}
		}
	}

	// ADO.NET's zombied transaction: once the database ended it, the provider transaction has no connection any more. An
	// ambient participant has no provider transaction to ask.
	private static bool EndedByTheDatabase(IDataTransaction transaction)
	{
		try
		{
			return transaction.DbTransaction.Connection is null;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Rolling back a savepoint failed; the failure it was undoing is rethrown")]
	private static partial void LogSavepointRollbackFailed(ILogger logger, Exception exception);
}
