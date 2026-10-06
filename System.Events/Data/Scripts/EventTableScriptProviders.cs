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
using System.Buffers;

namespace System.Events.Data.Scripts;

/// <summary>
/// Provides access to built-in event table script providers.
/// </summary>
public static class EventTableScriptProviders
{
	private static readonly SearchValues<char> NameCharacters =
		SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

	/// <summary>
	/// Gets SQL Server event table scripts.
	/// </summary>
	public static IEventTableScriptProvider SqlServer { get; } = new SqlServerEventTableScripts();

	/// <summary>
	/// Gets PostgreSQL event table scripts.
	/// </summary>
	public static IEventTableScriptProvider PostgreSql { get; } = new PostgreSqlEventTableScripts();

	/// <summary>
	/// Gets SQLite event table scripts.
	/// </summary>
	public static IEventTableScriptProvider Sqlite { get; } = new SqliteEventTableScripts();

	/// <summary>
	/// Throws unless every name is made of ASCII letters, digits and underscores: the scripts put the names inside quoted
	/// identifiers, string literals and index names, where any other character could end the quote.
	/// </summary>
	internal static void ThrowIfInvalidNames(string schema, string eventDomain, string eventInbox, string eventOutbox, string eventSnapshot)
	{
		ThrowIfInvalidName(schema, nameof(schema));
		ThrowIfInvalidName(eventDomain, nameof(eventDomain));
		ThrowIfInvalidName(eventInbox, nameof(eventInbox));
		ThrowIfInvalidName(eventOutbox, nameof(eventOutbox));
		ThrowIfInvalidName(eventSnapshot, nameof(eventSnapshot));
	}

	private static void ThrowIfInvalidName(string name, string paramName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name, paramName);
		if (name.AsSpan().ContainsAnyExcept(NameCharacters))
		{
			throw new ArgumentException($"'{name}' is not a valid name: use ASCII letters, digits and underscores.", paramName);
		}
	}
}
