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
/// SQL Server event table scripts: the schema and the EventDomain, EventInbox, EventOutbox and EventSnapshot tables
/// with their indexes, then the EventSubscriptions and EventSubscriptionDeadLetters tables in schema Event, created only
/// when missing.
/// </summary>
public sealed class SqlServerEventTableScripts : IEventTableScriptProvider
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
IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = '{{schema}}')
    EXEC('CREATE SCHEMA [{{schema}}]');

IF OBJECT_ID('[{{schema}}].[{{eventDomain}}]', 'U') IS NULL
CREATE TABLE [{{schema}}].[{{eventDomain}}] (
    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED,
    [StreamId] UNIQUEIDENTIFIER NOT NULL,
    [StreamVersion] BIGINT NOT NULL,
    [StreamName] NVARCHAR(500) NOT NULL,
    [Status] NVARCHAR(255) NOT NULL,
    [CausationId] NVARCHAR(100) NULL,
    [CorrelationId] NVARCHAR(100) NULL,
    [TraceParent] VARCHAR(55) NULL,
    [TraceState] VARCHAR(256) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [UpdatedOn] DATETIME2 NULL,
    [DeletedOn] DATETIME2 NULL,
    [EventName] NVARCHAR(500) NOT NULL,
    [EventVersion] INT NOT NULL CONSTRAINT DF_{{eventDomain}}_EventVersion DEFAULT 1,
    [CommitToken] ROWVERSION NOT NULL,
    [EventData] NVARCHAR(MAX) NOT NULL,
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL
);

IF OBJECT_ID('[{{schema}}].[{{eventInbox}}]', 'U') IS NULL
CREATE TABLE [{{schema}}].[{{eventInbox}}] (
    [KeyId] UNIQUEIDENTIFIER NOT NULL,
    [ErrorMessage] NVARCHAR(MAX) NULL,
    [AttemptCount] INT NOT NULL CONSTRAINT DF_{{eventInbox}}_AttemptCount DEFAULT 0,
    [NextAttemptOn] DATETIME2 NULL,
    [ClaimId] UNIQUEIDENTIFIER NULL,
    [Consumer] NVARCHAR(500) NOT NULL,
    [Status] NVARCHAR(255) NOT NULL,
    [CausationId] NVARCHAR(100) NULL,
    [CorrelationId] NVARCHAR(100) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [UpdatedOn] DATETIME2 NULL,
    [DeletedOn] DATETIME2 NULL,
	[EventName] NVARCHAR(500) NOT NULL,
	[EventVersion] INT NOT NULL CONSTRAINT DF_{{eventInbox}}_EventVersion DEFAULT 1,
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL,
    CONSTRAINT [PK_{{eventInbox}}] PRIMARY KEY NONCLUSTERED ([KeyId], [Consumer])
);

IF OBJECT_ID('[{{schema}}].[{{eventOutbox}}]', 'U') IS NULL
CREATE TABLE [{{schema}}].[{{eventOutbox}}] (
    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED,
    [ErrorMessage] NVARCHAR(MAX) NULL,
    [AttemptCount] INT NOT NULL CONSTRAINT DF_{{eventOutbox}}_AttemptCount DEFAULT 0,
    [NextAttemptOn] DATETIME2 NULL,
    [ClaimId] UNIQUEIDENTIFIER NULL,
    [PartitionKey] VARCHAR(100) NULL,
    [DeferralCount] INT NOT NULL CONSTRAINT DF_{{eventOutbox}}_DeferralCount DEFAULT 0,
    [Status] NVARCHAR(255) NOT NULL,
    [CausationId] NVARCHAR(100) NULL,
    [CorrelationId] NVARCHAR(100) NULL,
    [TraceParent] VARCHAR(55) NULL,
    [TraceState] VARCHAR(256) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [UpdatedOn] DATETIME2 NULL,
    [DeletedOn] DATETIME2 NULL,
    [EventName] NVARCHAR(500) NOT NULL,
    [EventVersion] INT NOT NULL CONSTRAINT DF_{{eventOutbox}}_EventVersion DEFAULT 1,
    [EventData] NVARCHAR(MAX) NOT NULL,
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL
);

IF OBJECT_ID('[{{schema}}].[{{eventSnapshot}}]', 'U') IS NULL
CREATE TABLE [{{schema}}].[{{eventSnapshot}}] (
    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED,
    [OwnerId] UNIQUEIDENTIFIER NOT NULL,
    [StreamVersion] BIGINT NOT NULL DEFAULT 0,
    [BusinessVersion] INT NOT NULL DEFAULT 0,
    [Status] NVARCHAR(255) NOT NULL,
    [CausationId] NVARCHAR(100) NULL,
    [CorrelationId] NVARCHAR(100) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [UpdatedOn] DATETIME2 NULL,
    [DeletedOn] DATETIME2 NULL,
    [EventName] NVARCHAR(500) NOT NULL,
    [EventVersion] INT NOT NULL CONSTRAINT DF_{{eventSnapshot}}_EventVersion DEFAULT 1,
    [EventData] NVARCHAR(MAX) NOT NULL,
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventDomain}}_StreamId_StreamVersion_Unique' AND object_id = OBJECT_ID('[{{schema}}].[{{eventDomain}}]'))
    CREATE UNIQUE INDEX [IX_{{eventDomain}}_StreamId_StreamVersion_Unique] ON [{{schema}}].[{{eventDomain}}] ([StreamId], [StreamVersion]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventDomain}}_StreamName' AND object_id = OBJECT_ID('[{{schema}}].[{{eventDomain}}]'))
    CREATE INDEX [IX_{{eventDomain}}_StreamName] ON [{{schema}}].[{{eventDomain}}] ([StreamName]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventDomain}}_Sequence' AND object_id = OBJECT_ID('[{{schema}}].[{{eventDomain}}]'))
    AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE type = 1 AND object_id = OBJECT_ID('[{{schema}}].[{{eventDomain}}]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_{{eventDomain}}_Sequence] ON [{{schema}}].[{{eventDomain}}] ([Sequence]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventDomain}}_CommitToken' AND object_id = OBJECT_ID('[{{schema}}].[{{eventDomain}}]'))
    CREATE INDEX [IX_{{eventDomain}}_CommitToken] ON [{{schema}}].[{{eventDomain}}] ([CommitToken]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventInbox}}_ClaimId' AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    CREATE INDEX [IX_{{eventInbox}}_ClaimId] ON [{{schema}}].[{{eventInbox}}] ([ClaimId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventInbox}}_Processing' AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    CREATE INDEX [IX_{{eventInbox}}_Processing] ON [{{schema}}].[{{eventInbox}}] ([Status], [NextAttemptOn], [Sequence]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventInbox}}_Retry' AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    CREATE INDEX [IX_{{eventInbox}}_Retry] ON [{{schema}}].[{{eventInbox}}] ([Status], [AttemptCount], [NextAttemptOn]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventInbox}}_Retention' AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    CREATE INDEX [IX_{{eventInbox}}_Retention] ON [{{schema}}].[{{eventInbox}}] ([Status], [UpdatedOn]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventInbox}}_Sequence' AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE type = 1 AND object_id = OBJECT_ID('[{{schema}}].[{{eventInbox}}]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_{{eventInbox}}_Sequence] ON [{{schema}}].[{{eventInbox}}] ([Sequence]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_ClaimId' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE INDEX [IX_{{eventOutbox}}_ClaimId] ON [{{schema}}].[{{eventOutbox}}] ([ClaimId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_Processing' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE INDEX [IX_{{eventOutbox}}_Processing] ON [{{schema}}].[{{eventOutbox}}] ([Status], [NextAttemptOn], [Sequence]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_Retry' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE INDEX [IX_{{eventOutbox}}_Retry] ON [{{schema}}].[{{eventOutbox}}] ([Status], [AttemptCount], [NextAttemptOn]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_PartitionKey' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE INDEX [IX_{{eventOutbox}}_PartitionKey] ON [{{schema}}].[{{eventOutbox}}] ([PartitionKey], [Sequence]) INCLUDE ([Status], [AttemptCount], [NextAttemptOn], [ClaimId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_Retention' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE INDEX [IX_{{eventOutbox}}_Retention] ON [{{schema}}].[{{eventOutbox}}] ([Status], [UpdatedOn]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventOutbox}}_Sequence' AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE type = 1 AND object_id = OBJECT_ID('[{{schema}}].[{{eventOutbox}}]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_{{eventOutbox}}_Sequence] ON [{{schema}}].[{{eventOutbox}}] ([Sequence]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventSnapshot}}_Sequence' AND object_id = OBJECT_ID('[{{schema}}].[{{eventSnapshot}}]'))
    AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE type = 1 AND object_id = OBJECT_ID('[{{schema}}].[{{eventSnapshot}}]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_{{eventSnapshot}}_Sequence] ON [{{schema}}].[{{eventSnapshot}}] ([Sequence]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_{{eventSnapshot}}_OwnerId_StreamVersion' AND object_id = OBJECT_ID('[{{schema}}].[{{eventSnapshot}}]'))
    CREATE INDEX [IX_{{eventSnapshot}}_OwnerId_StreamVersion] ON [{{schema}}].[{{eventSnapshot}}] ([OwnerId], [StreamVersion] DESC, [Sequence] DESC);

IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'Event')
    EXEC('CREATE SCHEMA [Event]');

IF OBJECT_ID('[Event].[EventSubscriptions]', 'U') IS NULL
CREATE TABLE [Event].[EventSubscriptions] (
    [Name] NVARCHAR(200) NOT NULL PRIMARY KEY,
    [Position] NVARCHAR(100) NOT NULL,
    [Owner] NVARCHAR(200) NULL,
    [LeaseUntil] DATETIME2 NULL,
    [Status] NVARCHAR(50) NOT NULL,
    [Failures] INT NOT NULL CONSTRAINT DF_EventSubscriptions_Failures DEFAULT 0,
    [LastError] NVARCHAR(4000) NULL,
    [UpdatedOn] DATETIME2 NOT NULL
);

IF OBJECT_ID('[Event].[EventSubscriptionDeadLetters]', 'U') IS NULL
CREATE TABLE [Event].[EventSubscriptionDeadLetters] (
    [SubscriptionName] NVARCHAR(200) NOT NULL,
    [EventId] UNIQUEIDENTIFIER NOT NULL,
    [Position] NVARCHAR(100) NOT NULL,
    [Error] NVARCHAR(4000) NOT NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    CONSTRAINT [PK_EventSubscriptionDeadLetters] PRIMARY KEY ([SubscriptionName], [EventId])
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventSubscriptionDeadLetters_CreatedOn' AND object_id = OBJECT_ID('[Event].[EventSubscriptionDeadLetters]'))
    CREATE INDEX [IX_EventSubscriptionDeadLetters_CreatedOn] ON [Event].[EventSubscriptionDeadLetters] ([CreatedOn]);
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
DROP TABLE IF EXISTS [Event].[EventSubscriptionDeadLetters];
DROP TABLE IF EXISTS [Event].[EventSubscriptions];
DROP TABLE IF EXISTS [{{schema}}].[{{eventSnapshot}}];
DROP TABLE IF EXISTS [{{schema}}].[{{eventOutbox}}];
DROP TABLE IF EXISTS [{{schema}}].[{{eventInbox}}];
DROP TABLE IF EXISTS [{{schema}}].[{{eventDomain}}];
""";
	}
}
