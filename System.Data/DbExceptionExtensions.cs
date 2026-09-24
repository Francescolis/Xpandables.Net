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
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Data;

/// <summary>
/// Classifies database failures.
/// </summary>
public static class DbExceptionExtensions
{
	private const string SqlServerExceptionType = "Microsoft.Data.SqlClient.SqlException";

	/// <summary>
	/// Gets a value indicating whether <paramref name="exception"/> is a failure that the same statement can be
	/// expected to overcome if it is simply run again: a deadlock victim or a serialization failure.
	/// </summary>
	/// <remarks>
	/// <para>Recognised are the provider's own <see cref="DbException.IsTransient"/> (Npgsql), the SQLSTATE of
	/// the <em>transaction rollback</em> class (<c>40001</c> serialization failure, <c>40P01</c> PostgreSQL
	/// deadlock — MySQL reports its deadlocks as <c>40001</c>), and SQL Server error 1205, the deadlock
	/// victim: Microsoft.Data.SqlClient reports neither <see cref="DbException.IsTransient"/> nor a SQLSTATE,
	/// so its error number is read from the exception.</para>
	/// <para>A statement that failed this way was rolled back; running it again is safe as long as the
	/// caller's own state is consistent with that rollback.</para>
	/// </remarks>
	/// <param name="exception">The database failure.</param>
	/// <returns><see langword="true"/> when running the statement again is expected to succeed.</returns>
	public static bool IsTransientFailure(this DbException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		if (exception.IsTransient || exception.SqlState is "40001" or "40P01")
		{
			return true;
		}

		return exception.GetType().FullName == SqlServerExceptionType && SqlServerErrorNumber(exception) == 1205;
	}

	[DynamicDependency("Number", SqlServerExceptionType, "Microsoft.Data.SqlClient")]
	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The property is preserved by DynamicDependency.")]
	private static int? SqlServerErrorNumber(DbException exception) =>
		exception.GetType().GetProperty("Number", BindingFlags.Public | BindingFlags.Instance)?.GetValue(exception) as int?;
}
