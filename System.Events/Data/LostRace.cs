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

namespace System.Events.Data;

/// <summary>
/// Whether an insert refused by a unique key lost a race to another writer, when a re-read cannot tell.
/// </summary>
/// <remarks>
/// A re-read sees the winner, except in a transaction that reads a snapshot — SQL Server SNAPSHOT, PostgreSQL REPEATABLE
/// READ or SERIALIZABLE — or one the database already rolled back, or while the winner still holds SQLite's write lock:
/// then only the error says it. The codes are read through System.Data's dialect definitions
/// (<see cref="SqlDialectDefinition.GetErrorCode"/>), without any reference to a provider: PostgreSQL's SqlState (23505 a
/// unique violation, 40001 a serialization failure), SQL Server's error number (2601/2627 a duplicate key, 3960 a snapshot
/// update conflict) and SQLite's primary result code: <c>SQLITE_CONSTRAINT</c> (19) with SQLite's unique-violation message
/// (the extended codes <c>SQLITE_CONSTRAINT_PRIMARYKEY</c> 1555 and <c>SQLITE_CONSTRAINT_UNIQUE</c> 2067 live only in a
/// property of Microsoft.Data.Sqlite's own exception type), <c>SQLITE_BUSY</c> (5) and <c>SQLITE_LOCKED</c> (6).
/// </remarks>
internal static class LostRace
{
	/// <summary>Whether the unit of work's transaction reads a snapshot, so that a re-read cannot see the winner.</summary>
	public static bool ReadsASnapshot(IDataUnitOfWork unitOfWork) =>
		unitOfWork.CurrentTransaction is
		{
			IsCompleted: false,
			IsolationLevel: IsolationLevel.Snapshot or IsolationLevel.RepeatableRead or IsolationLevel.Serializable,
		};

	/// <summary>Whether <paramref name="failure"/> says the key was taken: the row exists, written by another writer.</summary>
	/// <param name="failure">The provider's exception.</param>
	/// <param name="sqlServerUniqueError">The SQL Server error the contested key raises: 2601 for a unique index (a
	/// stream's version), 2627 for a primary key (an inbox row, a subscription row, a dead letter).</param>
	public static bool IsDuplicateKey(DbException failure, string sqlServerUniqueError) =>
		SqlDialectDefinition.PostgreSql.GetErrorCode(failure) == "23505"
		|| SqlDialectDefinition.SqlServer.GetErrorCode(failure) == sqlServerUniqueError
		|| (SqlDialectDefinition.Sqlite.GetErrorCode(failure) == "19"
			&& failure.Message.Contains("UNIQUE constraint failed", StringComparison.Ordinal));

	/// <summary>Whether <paramref name="failure"/> says the key was taken, the snapshot conflicted, or another SQLite
	/// connection holds the write lock: another writer may hold the contested key.</summary>
	/// <param name="failure">The provider's exception.</param>
	/// <param name="sqlServerUniqueError">The SQL Server error the contested key raises (see <see cref="IsDuplicateKey"/>).</param>
	public static bool IsReportedBy(DbException failure, string sqlServerUniqueError) =>
		IsDuplicateKey(failure, sqlServerUniqueError)
		|| SqlDialectDefinition.PostgreSql.GetErrorCode(failure) == "40001"
		|| SqlDialectDefinition.SqlServer.GetErrorCode(failure) == "3960"
		|| IsBusy(failure);

	/// <summary>Whether SQLite refused the write because another connection holds the database (<c>SQLITE_BUSY</c>,
	/// <c>SQLITE_LOCKED</c>): the other writer may take the same version, and a re-read cannot show it before it commits.</summary>
	/// <param name="failure">The provider's exception.</param>
	public static bool IsBusy(DbException failure) => SqlDialectDefinition.Sqlite.IsTransientWithoutEffect(failure);
}
