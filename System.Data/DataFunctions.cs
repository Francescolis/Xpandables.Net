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
namespace System.Data;

/// <summary>
/// Markers for values the database computes when the statement runs. The methods are never executed: the SQL builder
/// translates them in query predicates and in <see cref="DataUpdater{TData}"/> values.
/// </summary>
public static class DataFunctions
{
	/// <summary>
	/// The database's current UTC time, read when the statement runs: <c>SYSUTCDATETIME()</c> on SQL Server,
	/// <c>statement_timestamp()</c> on PostgreSQL (the statement's start, not the transaction's; a <c>timestamptz</c>: compare
	/// it with <c>timestamptz</c> columns),
	/// <c>UTC_TIMESTAMP(6)</c> on MySQL, <c>SYS_EXTRACT_UTC(SYSTIMESTAMP)</c> on Oracle and
	/// <c>strftime('%Y-%m-%d %H:%M:%f', 'now')</c> without trailing fractional zeros on SQLite. Every instance comparing
	/// it reads one clock, so leases and due times agree between machines whose clocks drift.
	/// </summary>
	/// <returns>Never returns: the method is a translation marker.</returns>
	/// <exception cref="InvalidOperationException">Always, when called outside a query predicate or an updater value.</exception>
	public static DateTime UtcNow() =>
		throw new InvalidOperationException(
			"DataFunctions.UtcNow is translated to the database's clock: use it inside a query predicate or a DataUpdater value.");
}
