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

/// <summary>
/// Inserts rows whose unique key another writer may have taken, so that the caller can read the winner.
/// </summary>
internal static partial class SavepointInsert
{
	/// <summary>
	/// Inserts the entities and returns the provider exception instead of throwing it. Inside an active transaction the
	/// insert runs under a savepoint, so a constraint violation rolls back only the insert: the caller can still read
	/// (PostgreSQL refuses every statement of a transaction after an error) and the outer transaction can still commit.
	/// </summary>
	/// <remarks>When the database rolled the whole transaction back (a SQL Server snapshot conflict, or a constraint
	/// violation under <c>XACT_ABORT</c>), the savepoint cannot be rolled back: a lost race (see <see cref="LostRace"/>)
	/// is then returned with <see cref="InsertFailure.TransactionAborted"/>, and any other failure is rethrown as is (the
	/// rollback's failure is logged), so a retry still recognises it.</remarks>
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
		CancellationToken cancellationToken)
	{
		// A savepoint needs a local transaction: outside one — no transaction, or an ambient System.Transactions one — the
		// insert runs as is.
		if (unitOfWork.CurrentTransaction is not { IsCompleted: false })
		{
			try
			{
				await insert(cancellationToken).ConfigureAwait(false);
				return null;
			}
			catch (DbException exception)
			{
				return new InsertFailure(exception, TransactionAborted: false);
			}
		}

		IDataTransaction savepoint = await unitOfWork.ConnectionScope
			.BeginSavepointAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);
		await using (savepoint.ConfigureAwait(false))
		{
			try
			{
				await insert(cancellationToken).ConfigureAwait(false);
				await savepoint.CommitAsync(cancellationToken).ConfigureAwait(false);
				return null;
			}
			catch (DbException exception)
			{
				try
				{
					await savepoint.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				}
#pragma warning disable CA1031 // Not swallowed: a lost race is returned, any other failure rethrown.
				catch (Exception rollbackFailure)
#pragma warning restore CA1031
				{
					// The database rolled the whole transaction back with the lost race: nothing can be read any more.
					if (LostRace.IsReportedBy(exception, sqlServerUniqueError))
					{
						return new InsertFailure(exception, TransactionAborted: true);
					}

					// The insert failure is the cause, rethrown as is so that a retry still recognises it; the rollback's is logged.
					LogRollbackFailed(logger, rollbackFailure);
					ExceptionDispatchInfo.Throw(exception);
				}

				return new InsertFailure(exception, TransactionAborted: false);
			}
		}
	}

	[LoggerMessage(Level = LogLevel.Error, Message = "Rolling back a failed insert's savepoint failed; the insert's own failure is rethrown")]
	private static partial void LogRollbackFailed(ILogger logger, Exception exception);
}
