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

/// <summary>When a <see cref="DataConnectionScope"/> gives the connection it opened back to the pool.</summary>
public enum DataConnectionRelease
{
	/// <summary>
	/// When a command completes (its reader closed) and no transaction is open: the connection returns to the pool and is
	/// opened again for the next command, so a scope that waits between commands holds no connection. The default. A
	/// connection to a database that lives only with it (a private in-memory SQLite database, <see cref="SqlDialectDefinition.KeepsConnectionOpen"/>)
	/// is kept until disposal, as with <see cref="OnDispose"/>.
	/// </summary>
	AfterCommand = 0,

	/// <summary>When the scope is disposed: session state (temporary tables, session settings) lives as long as the scope.</summary>
	OnDispose = 1,
}
