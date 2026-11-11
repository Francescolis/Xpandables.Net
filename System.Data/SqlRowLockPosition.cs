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

/// <summary>Where <see cref="SqlDialectDefinition.WriteRowLock"/> writes the lock of a row-locking read.</summary>
public enum SqlRowLockPosition
{
	/// <summary>After the table and its alias in the <c>FROM</c> clause (SQL Server table hints).</summary>
	AfterTable,

	/// <summary>At the end of the statement, after the ordering and the paging (<c>FOR UPDATE SKIP LOCKED</c>).</summary>
	End,
}
