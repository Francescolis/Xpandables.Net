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
/// SQLite event table scripts.
/// </summary>
public sealed class SqliteEventTableScripts : IEventTableScriptProvider
{
	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// <paramref name="schema"/> is ignored: SQLite has no schemas, and the SQLite dialect addresses the
	/// tables by name alone.
	/// </para>
	/// <para>
	/// <c>"Sequence"</c> is the table's <c>INTEGER PRIMARY KEY AUTOINCREMENT</c>, the only column SQLite
	/// generates: the stores never write it and read events in its order. It used to be a plain
	/// <c>NOT NULL</c> column that nothing filled, so every insert failed. The identifying keys are unique
	/// constraints — <c>"KeyId"</c>, and <c>("KeyId", "Consumer")</c> for the inbox.
	/// </para>
	/// </remarks>
	public string GetCreateAllTablesScript(
		string schema = "Event",
		string? eventDomain = "EventDomain",
		string? eventInbox = "EventInbox",
		string? eventOutbox = "EventOutbox",
		string? eventSnapshot = "EventSnapshot") => $$"""
CREATE TABLE IF NOT EXISTS "{{eventDomain}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "StreamId" TEXT NOT NULL,
    "StreamVersion" INTEGER NOT NULL,
    "StreamName" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventData" TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS "{{eventInbox}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL,
    "ErrorMessage" TEXT NULL,
    "AttemptCount" INTEGER NOT NULL DEFAULT 0,
    "NextAttemptOn" TEXT NULL,
    "ClaimId" TEXT NULL,
    "Consumer" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    UNIQUE ("KeyId", "Consumer")
);

CREATE TABLE IF NOT EXISTS "{{eventOutbox}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "ErrorMessage" TEXT NULL,
    "AttemptCount" INTEGER NOT NULL DEFAULT 0,
    "NextAttemptOn" TEXT NULL,
    "ClaimId" TEXT NULL,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventData" TEXT NOT NULL,
    "OrderingKey" TEXT NULL
);

CREATE TABLE IF NOT EXISTS "{{eventSnapshot}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "OwnerId" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventData" TEXT NOT NULL,
    "StreamVersion" INTEGER NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamId_StreamVersion_Unique" ON "{{eventDomain}}" ("StreamId", "StreamVersion");
CREATE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamName" ON "{{eventDomain}}" ("StreamName");

CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_ClaimId" ON "{{eventInbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Status_NextAttemptOn" ON "{{eventInbox}}" ("Status", "NextAttemptOn");

CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_ClaimId" ON "{{eventOutbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Status_NextAttemptOn" ON "{{eventOutbox}}" ("Status", "NextAttemptOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_OrderingKey_Sequence" ON "{{eventOutbox}}" ("OrderingKey", "Sequence") WHERE "OrderingKey" IS NOT NULL;

CREATE INDEX IF NOT EXISTS "IX_{{eventSnapshot}}_OwnerId" ON "{{eventSnapshot}}" ("OwnerId", "Sequence");
""";

	/// <inheritdoc />
	public string GetDropAllTablesScript(
		string schema = "Event",
		string? eventDomain = "EventDomain",
		string? eventInbox = "EventInbox",
		string? eventOutbox = "EventOutbox",
		string? eventSnapshot = "EventSnapshot") => """
DROP TRIGGER IF EXISTS "TR_{{eventSnapshot}}_Sequence";
DROP TRIGGER IF EXISTS "TR_{{eventOutbox}}_Sequence";
DROP TRIGGER IF EXISTS "TR_{{eventInbox}}_Sequence";
DROP TRIGGER IF EXISTS "TR_{{eventDomain}}_Sequence";
DROP TABLE IF EXISTS "{{eventSnapshot}}";
DROP TABLE IF EXISTS "{{eventOutbox}}";
DROP TABLE IF EXISTS "{{eventInbox}}";
DROP TABLE IF EXISTS "{{eventDomain}}";
""";
}
