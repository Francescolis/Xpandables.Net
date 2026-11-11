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
	public string GetCreateAllTablesScript(
		string schema = "Event",
		string eventDomain = "EventDomain",
		string eventInbox = "EventInbox",
		string eventOutbox = "EventOutbox",
		string eventSnapshot = "EventSnapshot")
	{
		EventTableScriptProviders.ThrowIfInvalidNames(schema, eventDomain, eventInbox, eventOutbox, eventSnapshot);
		return $$"""
CREATE TABLE IF NOT EXISTS "{{eventDomain}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "StreamId" TEXT NOT NULL,
    "StreamVersion" INTEGER NOT NULL,
    "StreamName" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "TraceParent" TEXT NULL,
    "TraceState" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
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
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    UNIQUE ("KeyId", "Consumer")
);

CREATE TABLE IF NOT EXISTS "{{eventOutbox}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "ErrorMessage" TEXT NULL,
    "AttemptCount" INTEGER NOT NULL DEFAULT 0,
    "NextAttemptOn" TEXT NULL,
    "ClaimId" TEXT NULL,
    "PartitionKey" TEXT NULL,
    "DeferralCount" INTEGER NOT NULL DEFAULT 0,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "TraceParent" TEXT NULL,
    "TraceState" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    "EventData" TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS "{{eventSnapshot}}" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "OwnerId" TEXT NOT NULL,
    "StreamVersion" INTEGER NOT NULL DEFAULT 0,
    "BusinessVersion" INTEGER NOT NULL DEFAULT 0,
    "Status" TEXT NOT NULL,
    "CausationId" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NULL,
    "DeletedOn" TEXT NULL,
    "EventName" TEXT NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    "EventData" TEXT NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamId_StreamVersion_Unique" ON "{{eventDomain}}" ("StreamId", "StreamVersion");
CREATE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamName" ON "{{eventDomain}}" ("StreamName");

CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_ClaimId" ON "{{eventInbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Processing" ON "{{eventInbox}}" ("Status", "NextAttemptOn", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Retry" ON "{{eventInbox}}" ("Status", "AttemptCount", "NextAttemptOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Retention" ON "{{eventInbox}}" ("Status", "UpdatedOn");

CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_ClaimId" ON "{{eventOutbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Processing" ON "{{eventOutbox}}" ("Status", "NextAttemptOn", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Retry" ON "{{eventOutbox}}" ("Status", "AttemptCount", "NextAttemptOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_PartitionKey" ON "{{eventOutbox}}" ("PartitionKey", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Retention" ON "{{eventOutbox}}" ("Status", "UpdatedOn");

CREATE INDEX IF NOT EXISTS "IX_{{eventSnapshot}}_OwnerId_StreamVersion" ON "{{eventSnapshot}}" ("OwnerId", "StreamVersion" DESC, "Sequence" DESC);

CREATE TABLE IF NOT EXISTS "EventSubscriptions" (
    "Name" TEXT NOT NULL PRIMARY KEY,
    "Position" TEXT NOT NULL,
    "Owner" TEXT NULL,
    "LeaseUntil" TEXT NULL,
    "Status" TEXT NOT NULL,
    "Failures" INTEGER NOT NULL DEFAULT 0,
    "LastError" TEXT NULL,
    "UpdatedOn" TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS "EventSubscriptionDeadLetters" (
    "SubscriptionName" TEXT NOT NULL,
    "EventId" TEXT NOT NULL,
    "Position" TEXT NOT NULL,
    "Error" TEXT NOT NULL,
    "CreatedOn" TEXT NOT NULL,
    PRIMARY KEY ("SubscriptionName", "EventId")
);

CREATE INDEX IF NOT EXISTS "IX_EventSubscriptionDeadLetters_CreatedOn" ON "EventSubscriptionDeadLetters" ("CreatedOn");
""";
	}

	/// <inheritdoc />
	public string GetDropAllTablesScript(
		string schema = "Event",
		string eventDomain = "EventDomain",
		string eventInbox = "EventInbox",
		string eventOutbox = "EventOutbox",
		string eventSnapshot = "EventSnapshot")
	{
		EventTableScriptProviders.ThrowIfInvalidNames(schema, eventDomain, eventInbox, eventOutbox, eventSnapshot);
		return $$"""
DROP TABLE IF EXISTS "EventSubscriptionDeadLetters";
DROP TABLE IF EXISTS "EventSubscriptions";
DROP TABLE IF EXISTS "{{eventSnapshot}}";
DROP TABLE IF EXISTS "{{eventOutbox}}";
DROP TABLE IF EXISTS "{{eventInbox}}";
DROP TABLE IF EXISTS "{{eventDomain}}";
""";
	}
}
