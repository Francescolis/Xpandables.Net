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
/// PostgreSQL event table scripts.
/// </summary>
public sealed class PostgreSqlEventTableScripts : IEventTableScriptProvider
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
CREATE SCHEMA IF NOT EXISTS "{{schema}}";

CREATE TABLE IF NOT EXISTS "{{schema}}"."{{eventDomain}}" (
    "KeyId" UUID NOT NULL PRIMARY KEY,
    "StreamId" UUID NOT NULL,
    "StreamVersion" BIGINT NOT NULL,
    "StreamName" VARCHAR(500) NOT NULL,
    "Status" VARCHAR(255) NOT NULL,
    "CausationId" VARCHAR(100) NULL,
    "CorrelationId" VARCHAR(100) NULL,
    "TraceParent" VARCHAR(55) NULL,
    "TraceState" VARCHAR(256) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "UpdatedOn" TIMESTAMPTZ NULL,
    "DeletedOn" TIMESTAMPTZ NULL,
    "EventName" VARCHAR(500) NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    "CommitToken" XID8 NOT NULL DEFAULT pg_current_xact_id(),
    "EventData" TEXT NOT NULL,
    "Sequence" BIGSERIAL NOT NULL
);

CREATE TABLE IF NOT EXISTS "{{schema}}"."{{eventInbox}}" (
    "KeyId" UUID NOT NULL,
    "ErrorMessage" TEXT NULL,
    "AttemptCount" INTEGER NOT NULL DEFAULT 0,
    "NextAttemptOn" TIMESTAMPTZ NULL,
    "ClaimId" UUID NULL,
    "Consumer" VARCHAR(500) NOT NULL,
    "Status" VARCHAR(255) NOT NULL,
    "CausationId" VARCHAR(100) NULL,
    "CorrelationId" VARCHAR(100) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "UpdatedOn" TIMESTAMPTZ NULL,
    "DeletedOn" TIMESTAMPTZ NULL,
	"EventName" VARCHAR(500) NOT NULL,
	"EventVersion" INTEGER NOT NULL DEFAULT 1,
    "Sequence" BIGSERIAL NOT NULL,
    PRIMARY KEY ("KeyId", "Consumer")
);

CREATE TABLE IF NOT EXISTS "{{schema}}"."{{eventOutbox}}" (
    "KeyId" UUID NOT NULL PRIMARY KEY,
    "ErrorMessage" TEXT NULL,
    "AttemptCount" INTEGER NOT NULL DEFAULT 0,
    "NextAttemptOn" TIMESTAMPTZ NULL,
    "ClaimId" UUID NULL,
    "PartitionKey" VARCHAR(100) NULL,
    "DeferralCount" INTEGER NOT NULL DEFAULT 0,
    "Status" VARCHAR(255) NOT NULL,
    "CausationId" VARCHAR(100) NULL,
    "CorrelationId" VARCHAR(100) NULL,
    "TraceParent" VARCHAR(55) NULL,
    "TraceState" VARCHAR(256) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "UpdatedOn" TIMESTAMPTZ NULL,
    "DeletedOn" TIMESTAMPTZ NULL,
    "EventName" VARCHAR(500) NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    "EventData" TEXT NOT NULL,
    "Sequence" BIGSERIAL NOT NULL
);

CREATE TABLE IF NOT EXISTS "{{schema}}"."{{eventSnapshot}}" (
    "KeyId" UUID NOT NULL PRIMARY KEY,
    "OwnerId" UUID NOT NULL,
    "StreamVersion" BIGINT NOT NULL DEFAULT 0,
    "BusinessVersion" INTEGER NOT NULL DEFAULT 0,
    "Status" VARCHAR(255) NOT NULL,
    "CausationId" VARCHAR(100) NULL,
    "CorrelationId" VARCHAR(100) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "UpdatedOn" TIMESTAMPTZ NULL,
    "DeletedOn" TIMESTAMPTZ NULL,
    "EventName" VARCHAR(500) NOT NULL,
    "EventVersion" INTEGER NOT NULL DEFAULT 1,
    "EventData" TEXT NOT NULL,
    "Sequence" BIGSERIAL NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamId_StreamVersion_Unique" ON "{{schema}}"."{{eventDomain}}" ("StreamId", "StreamVersion");
CREATE INDEX IF NOT EXISTS "IX_{{eventDomain}}_StreamName" ON "{{schema}}"."{{eventDomain}}" ("StreamName");
CREATE INDEX IF NOT EXISTS "IX_{{eventDomain}}_Sequence" ON "{{schema}}"."{{eventDomain}}" ("Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventDomain}}_CommitToken" ON "{{schema}}"."{{eventDomain}}" ("CommitToken", "Sequence");

CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_ClaimId" ON "{{schema}}"."{{eventInbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Processing" ON "{{schema}}"."{{eventInbox}}" ("Status", "NextAttemptOn", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Retry" ON "{{schema}}"."{{eventInbox}}" ("Status", "AttemptCount", "NextAttemptOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Retention" ON "{{schema}}"."{{eventInbox}}" ("Status", "UpdatedOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventInbox}}_Sequence" ON "{{schema}}"."{{eventInbox}}" ("Sequence");

CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_ClaimId" ON "{{schema}}"."{{eventOutbox}}" ("ClaimId");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Processing" ON "{{schema}}"."{{eventOutbox}}" ("Status", "NextAttemptOn", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Retry" ON "{{schema}}"."{{eventOutbox}}" ("Status", "AttemptCount", "NextAttemptOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_PartitionKey" ON "{{schema}}"."{{eventOutbox}}" ("PartitionKey", "Sequence");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Retention" ON "{{schema}}"."{{eventOutbox}}" ("Status", "UpdatedOn");
CREATE INDEX IF NOT EXISTS "IX_{{eventOutbox}}_Sequence" ON "{{schema}}"."{{eventOutbox}}" ("Sequence");

CREATE INDEX IF NOT EXISTS "IX_{{eventSnapshot}}_OwnerId_StreamVersion" ON "{{schema}}"."{{eventSnapshot}}" ("OwnerId", "StreamVersion" DESC, "Sequence" DESC);

CREATE SCHEMA IF NOT EXISTS "Event";

CREATE TABLE IF NOT EXISTS "Event"."EventSubscriptions" (
    "Name" VARCHAR(200) NOT NULL PRIMARY KEY,
    "Position" VARCHAR(100) NOT NULL,
    "Owner" VARCHAR(200) NULL,
    "LeaseUntil" TIMESTAMPTZ NULL,
    "Status" VARCHAR(50) NOT NULL,
    "Failures" INTEGER NOT NULL DEFAULT 0,
    "LastError" VARCHAR(4000) NULL,
    "UpdatedOn" TIMESTAMPTZ NOT NULL
);

CREATE TABLE IF NOT EXISTS "Event"."EventSubscriptionDeadLetters" (
    "SubscriptionName" VARCHAR(200) NOT NULL,
    "EventId" UUID NOT NULL,
    "Position" VARCHAR(100) NOT NULL,
    "Error" VARCHAR(4000) NOT NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    PRIMARY KEY ("SubscriptionName", "EventId")
);

CREATE INDEX IF NOT EXISTS "IX_EventSubscriptionDeadLetters_CreatedOn" ON "Event"."EventSubscriptionDeadLetters" ("CreatedOn");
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
DROP TABLE IF EXISTS "Event"."EventSubscriptionDeadLetters";
DROP TABLE IF EXISTS "Event"."EventSubscriptions";
DROP TABLE IF EXISTS "{{schema}}"."{{eventSnapshot}}";
DROP TABLE IF EXISTS "{{schema}}"."{{eventOutbox}}";
DROP TABLE IF EXISTS "{{schema}}"."{{eventInbox}}";
DROP TABLE IF EXISTS "{{schema}}"."{{eventDomain}}";
""";
	}
}
