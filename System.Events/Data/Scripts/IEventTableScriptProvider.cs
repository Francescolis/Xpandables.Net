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
namespace System.Events.Data.Scripts;

/// <summary>
/// Provides SQL scripts for creating and dropping event store tables.
/// </summary>
public interface IEventTableScriptProvider
{
	/// <summary>
	/// Gets the SQL script to create all event tables: the four named by the arguments and, in schema <c>Event</c> whatever
	/// <paramref name="schema"/> is (created when missing), <c>EventSubscriptions</c> and <c>EventSubscriptionDeadLetters</c>
	/// (fixed names and schema: the internal subscription records map them there).
	/// </summary>
	/// <param name="schema">Schema name for the tables.</param>
	/// <param name="eventDomain">Table name for the event domain.</param>
	/// <param name="eventInbox">Table name for the event inbox.</param>
	/// <param name="eventOutbox">Table name for the event outbox.</param>
	/// <param name="eventSnapshot">Table name for the event snapshot.</param>
	/// <returns>The SQL script.</returns>
	/// <exception cref="ArgumentException">A name is empty or holds a character other than an ASCII letter, a digit or an
	/// underscore.</exception>
	string GetCreateAllTablesScript(
		string schema = "Event",
		string eventDomain = "EventDomain",
		string eventInbox = "EventInbox",
		string eventOutbox = "EventOutbox",
		string eventSnapshot = "EventSnapshot");

	/// <summary>
	/// Gets the SQL script to drop all event tables, the subscription tables included.
	/// </summary>
	/// <remarks>The subscription tables have fixed names in schema <c>Event</c>, whatever <paramref name="schema"/>: they
	/// are dropped with the event tables of any schema, and with them the subscriptions of every event store in the
	/// database.</remarks>
	/// <param name="schema">Schema name for the tables.</param>
	/// <param name="eventDomain">Table name for the event domain.</param>
	/// <param name="eventInbox">Table name for the event inbox.</param>
	/// <param name="eventOutbox">Table name for the event outbox.</param>
	/// <param name="eventSnapshot">Table name for the event snapshot.</param>
	/// <returns>The SQL script.</returns>
	/// <exception cref="ArgumentException">A name is empty or holds a character other than an ASCII letter, a digit or an
	/// underscore.</exception>
	string GetDropAllTablesScript(
		string schema = "Event",
		string eventDomain = "EventDomain",
		string eventInbox = "EventInbox",
		string eventOutbox = "EventOutbox",
		string eventSnapshot = "EventSnapshot");
}
