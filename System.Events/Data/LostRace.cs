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
/// READ or SERIALIZABLE — or one the database already rolled back: then only the error says it. PostgreSQL reports the
/// unique violation as SqlState 23505 and the serialization failure as 40001. SqlClient sets no SqlState: it writes the
/// server's error number into <c>Exception.Data["HelpLink.EvtID"]</c> (with <c>Data["HelpLink.EvtSrc"]</c> =
/// <c>"MSSQLServer"</c>), read here without any reference to it; 3960 is the snapshot update conflict.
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

	/// <summary>Whether <paramref name="failure"/> says the key was taken, or the snapshot conflicted.</summary>
	/// <param name="failure">The provider's exception.</param>
	/// <param name="sqlServerUniqueError">The SQL Server error the contested key raises: 2601 for a unique index (a
	/// stream's version), 2627 for a primary key (an inbox row).</param>
	public static bool IsReportedBy(DbException failure, string sqlServerUniqueError) =>
		failure.SqlState is "23505" or "40001"
		|| (failure.Data["HelpLink.EvtSrc"] is "MSSQLServer"
			&& failure.Data["HelpLink.EvtID"] is string number
			&& (number == sqlServerUniqueError || number == "3960"));
}
