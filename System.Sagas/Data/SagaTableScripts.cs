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
using System.Data;

namespace System.Sagas.Data;

/// <summary>The SQL scripts of the saga tables (<c>SagaInstance</c>, <c>SagaCorrelation</c>, <c>SagaHistory</c>, in schema
/// <c>Saga</c>): they create only missing objects.</summary>
public interface ISagaTableScriptProvider
{
	/// <summary>Returns the script that creates the saga tables and their indexes.</summary>
	/// <returns>The script.</returns>
	string GetCreateTablesScript();

	/// <summary>Returns the script that drops the saga tables.</summary>
	/// <returns>The script.</returns>
	string GetDropTablesScript();
}

/// <summary>The built-in script providers.</summary>
public static class SagaTableScriptProviders
{
	/// <summary>Gets the SQL Server scripts.</summary>
	public static ISagaTableScriptProvider SqlServer { get; } = new SqlServerSagaTableScripts();

	/// <summary>Gets the PostgreSQL scripts.</summary>
	public static ISagaTableScriptProvider PostgreSql { get; } = new PostgreSqlSagaTableScripts();

	/// <summary>Gets the SQLite scripts (no schema: the tables live in the main database).</summary>
	public static ISagaTableScriptProvider Sqlite { get; } = new SqliteSagaTableScripts();

	/// <summary>Returns the scripts of a dialect.</summary>
	/// <param name="dialect">The dialect.</param>
	/// <returns>The scripts.</returns>
	/// <exception cref="NotSupportedException">The dialect has no saga scripts (the dialects of Xpandables.Events are supported).</exception>
	public static ISagaTableScriptProvider For(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => SqlServer,
		SqlDialect.PostgreSql => PostgreSql,
		SqlDialect.SQLite => Sqlite,
		_ => throw new NotSupportedException($"Xpandables.Sagas has no scripts for {dialect}: SQL Server, PostgreSQL and SQLite are supported."),
	};

	/// <summary>Writes the create and drop scripts to <paramref name="directory"/> (<c>CreateSagaTables.sql</c>,
	/// <c>DropSagaTables.sql</c>).</summary>
	/// <param name="provider">The provider.</param>
	/// <param name="directory">The directory, created when missing.</param>
	public static void ExportScripts(ISagaTableScriptProvider provider, string directory)
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentException.ThrowIfNullOrWhiteSpace(directory);
		_ = Directory.CreateDirectory(directory);
		File.WriteAllText(Path.Combine(directory, "CreateSagaTables.sql"), provider.GetCreateTablesScript());
		File.WriteAllText(Path.Combine(directory, "DropSagaTables.sql"), provider.GetDropTablesScript());
	}
}

/// <summary>The SQL Server saga tables: the GUID keys are non-clustered and each table is clustered on its
/// <c>Sequence</c> identity, as the event tables.</summary>
public sealed class SqlServerSagaTableScripts : ISagaTableScriptProvider
{
	/// <inheritdoc/>
	public string GetCreateTablesScript() => """
IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'Saga')
    EXEC('CREATE SCHEMA [Saga]');

IF OBJECT_ID('[Saga].[SagaInstance]', 'U') IS NULL
CREATE TABLE [Saga].[SagaInstance] (
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL,
    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED,
    [Name] NVARCHAR(200) NOT NULL,
    [DefinitionVersion] INT NOT NULL,
    [CorrelationId] NVARCHAR(100) NOT NULL,
    [Status] NVARCHAR(50) NOT NULL,
    [CurrentState] NVARCHAR(200) NOT NULL,
    [ActiveSteps] NVARCHAR(MAX) NOT NULL,
    [CompletedSteps] NVARCHAR(MAX) NOT NULL,
    [PastPivot] BIT NOT NULL,
    [Data] NVARCHAR(MAX) NOT NULL,
    [Metadata] NVARCHAR(MAX) NOT NULL,
    [Version] BIGINT NOT NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [UpdatedOn] DATETIME2 NOT NULL,
    [CompletedOn] DATETIME2 NULL,
    [DeadlineOn] DATETIME2 NULL,
    [EndReason] NVARCHAR(50) NULL,
    [EndDetail] NVARCHAR(4000) NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaInstance_Sequence' AND object_id = OBJECT_ID('[Saga].[SagaInstance]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_SagaInstance_Sequence] ON [Saga].[SagaInstance] ([Sequence]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaInstance_Status_Name' AND object_id = OBJECT_ID('[Saga].[SagaInstance]'))
    CREATE INDEX [IX_SagaInstance_Status_Name] ON [Saga].[SagaInstance] ([Status], [Name], [DefinitionVersion]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaInstance_Status_DeadlineOn' AND object_id = OBJECT_ID('[Saga].[SagaInstance]'))
    CREATE INDEX [IX_SagaInstance_Status_DeadlineOn] ON [Saga].[SagaInstance] ([Status], [DeadlineOn]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaInstance_CompletedOn' AND object_id = OBJECT_ID('[Saga].[SagaInstance]'))
    CREATE INDEX [IX_SagaInstance_CompletedOn] ON [Saga].[SagaInstance] ([CompletedOn]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaInstance_CreatedOn' AND object_id = OBJECT_ID('[Saga].[SagaInstance]'))
    CREATE INDEX [IX_SagaInstance_CreatedOn] ON [Saga].[SagaInstance] ([CreatedOn] DESC);

IF OBJECT_ID('[Saga].[SagaCorrelation]', 'U') IS NULL
CREATE TABLE [Saga].[SagaCorrelation] (
    [SagaName] NVARCHAR(200) NOT NULL,
    [CorrelationKey] NVARCHAR(200) NOT NULL,
    [SagaId] UNIQUEIDENTIFIER NOT NULL,
    [Step] NVARCHAR(200) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    PRIMARY KEY ([SagaName], [CorrelationKey])
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaCorrelation_SagaId' AND object_id = OBJECT_ID('[Saga].[SagaCorrelation]'))
    CREATE INDEX [IX_SagaCorrelation_SagaId] ON [Saga].[SagaCorrelation] ([SagaId]);

IF OBJECT_ID('[Saga].[SagaHistory]', 'U') IS NULL
CREATE TABLE [Saga].[SagaHistory] (
    [Sequence] BIGINT IDENTITY(1,1) NOT NULL,
    [KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY NONCLUSTERED,
    [SagaId] UNIQUEIDENTIFIER NOT NULL,
    [SagaName] NVARCHAR(200) NOT NULL,
    [Version] BIGINT NOT NULL,
    [Position] INT NOT NULL,
    [Kind] NVARCHAR(50) NOT NULL,
    [FromState] NVARCHAR(200) NULL,
    [ToState] NVARCHAR(200) NULL,
    [Step] NVARCHAR(200) NULL,
    [EventId] UNIQUEIDENTIFIER NULL,
    [EventName] NVARCHAR(200) NULL,
    [CorrelationId] NVARCHAR(100) NULL,
    [Detail] NVARCHAR(4000) NULL,
    [CreatedOn] DATETIME2 NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaHistory_Sequence' AND object_id = OBJECT_ID('[Saga].[SagaHistory]'))
    CREATE UNIQUE CLUSTERED INDEX [IX_SagaHistory_Sequence] ON [Saga].[SagaHistory] ([Sequence]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaHistory_SagaId' AND object_id = OBJECT_ID('[Saga].[SagaHistory]'))
    CREATE INDEX [IX_SagaHistory_SagaId] ON [Saga].[SagaHistory] ([SagaId], [CreatedOn], [Version], [Position]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SagaHistory_CreatedOn' AND object_id = OBJECT_ID('[Saga].[SagaHistory]'))
    CREATE INDEX [IX_SagaHistory_CreatedOn] ON [Saga].[SagaHistory] ([CreatedOn]);
""";

	/// <inheritdoc/>
	public string GetDropTablesScript() => """
DROP TABLE IF EXISTS [Saga].[SagaHistory];
DROP TABLE IF EXISTS [Saga].[SagaCorrelation];
DROP TABLE IF EXISTS [Saga].[SagaInstance];
""";
}

/// <summary>The PostgreSQL saga tables.</summary>
public sealed class PostgreSqlSagaTableScripts : ISagaTableScriptProvider
{
	/// <inheritdoc/>
	public string GetCreateTablesScript() => """
CREATE SCHEMA IF NOT EXISTS "Saga";

CREATE TABLE IF NOT EXISTS "Saga"."SagaInstance" (
    "Sequence" BIGSERIAL NOT NULL,
    "KeyId" UUID NOT NULL PRIMARY KEY,
    "Name" VARCHAR(200) NOT NULL,
    "DefinitionVersion" INTEGER NOT NULL,
    "CorrelationId" VARCHAR(100) NOT NULL,
    "Status" VARCHAR(50) NOT NULL,
    "CurrentState" VARCHAR(200) NOT NULL,
    "ActiveSteps" TEXT NOT NULL,
    "CompletedSteps" TEXT NOT NULL,
    "PastPivot" BOOLEAN NOT NULL,
    "Data" TEXT NOT NULL,
    "Metadata" TEXT NOT NULL,
    "Version" BIGINT NOT NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "UpdatedOn" TIMESTAMPTZ NOT NULL,
    "CompletedOn" TIMESTAMPTZ NULL,
    "DeadlineOn" TIMESTAMPTZ NULL,
    "EndReason" VARCHAR(50) NULL,
    "EndDetail" VARCHAR(4000) NULL
);

CREATE INDEX IF NOT EXISTS "IX_SagaInstance_Status_Name" ON "Saga"."SagaInstance" ("Status", "Name", "DefinitionVersion");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_Status_DeadlineOn" ON "Saga"."SagaInstance" ("Status", "DeadlineOn");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_CompletedOn" ON "Saga"."SagaInstance" ("CompletedOn");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_CreatedOn" ON "Saga"."SagaInstance" ("CreatedOn" DESC);

CREATE TABLE IF NOT EXISTS "Saga"."SagaCorrelation" (
    "SagaName" VARCHAR(200) NOT NULL,
    "CorrelationKey" VARCHAR(200) NOT NULL,
    "SagaId" UUID NOT NULL,
    "Step" VARCHAR(200) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    PRIMARY KEY ("SagaName", "CorrelationKey")
);

CREATE INDEX IF NOT EXISTS "IX_SagaCorrelation_SagaId" ON "Saga"."SagaCorrelation" ("SagaId");

CREATE TABLE IF NOT EXISTS "Saga"."SagaHistory" (
    "Sequence" BIGSERIAL NOT NULL,
    "KeyId" UUID NOT NULL PRIMARY KEY,
    "SagaId" UUID NOT NULL,
    "SagaName" VARCHAR(200) NOT NULL,
    "Version" BIGINT NOT NULL,
    "Position" INTEGER NOT NULL,
    "Kind" VARCHAR(50) NOT NULL,
    "FromState" VARCHAR(200) NULL,
    "ToState" VARCHAR(200) NULL,
    "Step" VARCHAR(200) NULL,
    "EventId" UUID NULL,
    "EventName" VARCHAR(200) NULL,
    "CorrelationId" VARCHAR(100) NULL,
    "Detail" VARCHAR(4000) NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL
);

CREATE INDEX IF NOT EXISTS "IX_SagaHistory_SagaId" ON "Saga"."SagaHistory" ("SagaId", "CreatedOn", "Version", "Position");
CREATE INDEX IF NOT EXISTS "IX_SagaHistory_CreatedOn" ON "Saga"."SagaHistory" ("CreatedOn");
""";

	/// <inheritdoc/>
	public string GetDropTablesScript() => """
DROP TABLE IF EXISTS "Saga"."SagaHistory";
DROP TABLE IF EXISTS "Saga"."SagaCorrelation";
DROP TABLE IF EXISTS "Saga"."SagaInstance";
""";
}

/// <summary>The SQLite saga tables (bare names: SQLite has no schemas).</summary>
public sealed class SqliteSagaTableScripts : ISagaTableScriptProvider
{
	/// <inheritdoc/>
	public string GetCreateTablesScript() => """
CREATE TABLE IF NOT EXISTS "SagaInstance" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "Name" TEXT NOT NULL,
    "DefinitionVersion" INTEGER NOT NULL,
    "CorrelationId" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "CurrentState" TEXT NOT NULL,
    "ActiveSteps" TEXT NOT NULL,
    "CompletedSteps" TEXT NOT NULL,
    "PastPivot" INTEGER NOT NULL,
    "Data" TEXT NOT NULL,
    "Metadata" TEXT NOT NULL,
    "Version" INTEGER NOT NULL,
    "CreatedOn" TEXT NOT NULL,
    "UpdatedOn" TEXT NOT NULL,
    "CompletedOn" TEXT NULL,
    "DeadlineOn" TEXT NULL,
    "EndReason" TEXT NULL,
    "EndDetail" TEXT NULL
);

CREATE INDEX IF NOT EXISTS "IX_SagaInstance_Status_Name" ON "SagaInstance" ("Status", "Name", "DefinitionVersion");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_Status_DeadlineOn" ON "SagaInstance" ("Status", "DeadlineOn");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_CompletedOn" ON "SagaInstance" ("CompletedOn");
CREATE INDEX IF NOT EXISTS "IX_SagaInstance_CreatedOn" ON "SagaInstance" ("CreatedOn" DESC);

CREATE TABLE IF NOT EXISTS "SagaCorrelation" (
    "SagaName" TEXT NOT NULL,
    "CorrelationKey" TEXT NOT NULL,
    "SagaId" TEXT NOT NULL,
    "Step" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    PRIMARY KEY ("SagaName", "CorrelationKey")
);

CREATE INDEX IF NOT EXISTS "IX_SagaCorrelation_SagaId" ON "SagaCorrelation" ("SagaId");

CREATE TABLE IF NOT EXISTS "SagaHistory" (
    "Sequence" INTEGER PRIMARY KEY AUTOINCREMENT,
    "KeyId" TEXT NOT NULL UNIQUE,
    "SagaId" TEXT NOT NULL,
    "SagaName" TEXT NOT NULL,
    "Version" INTEGER NOT NULL,
    "Position" INTEGER NOT NULL,
    "Kind" TEXT NOT NULL,
    "FromState" TEXT NULL,
    "ToState" TEXT NULL,
    "Step" TEXT NULL,
    "EventId" TEXT NULL,
    "EventName" TEXT NULL,
    "CorrelationId" TEXT NULL,
    "Detail" TEXT NULL,
    "CreatedOn" TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS "IX_SagaHistory_SagaId" ON "SagaHistory" ("SagaId", "CreatedOn", "Version", "Position");
CREATE INDEX IF NOT EXISTS "IX_SagaHistory_CreatedOn" ON "SagaHistory" ("CreatedOn");
""";

	/// <inheritdoc/>
	public string GetDropTablesScript() => """
DROP TABLE IF EXISTS "SagaHistory";
DROP TABLE IF EXISTS "SagaCorrelation";
DROP TABLE IF EXISTS "SagaInstance";
""";
}
