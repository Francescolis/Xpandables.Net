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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.Data;

namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The table <see cref="DataIdempotencyStore"/> keeps its entries in — <c>IdempotencyEntries</c>, in the
/// connection's default schema, keyed by idempotency key, request name and scope, indexed by expiry — for each dialect
/// of Xpandables.Data.
/// </summary>
/// <remarks>Keys, request names and scopes compare case-sensitively on every dialect: SQL Server and MySQL declare
/// binary collations on these columns, where their default collations ignore case. The <c>Scope</c> column is never
/// <c>NULL</c> (a primary key column): an unscoped key is stored with a single space.</remarks>
public static class IdempotencyTableScripts
{
	/// <summary>The table name.</summary>
	public const string TableName = "IdempotencyEntries";

	private const string SqlServerCreate = """
CREATE TABLE [IdempotencyEntries] (
    [IdempotencyKey] VARCHAR(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [RequestName] VARCHAR(400) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [Scope] VARCHAR(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
    [StatusCode] INT NOT NULL,
    [ResponseJson] NVARCHAR(MAX) NULL,
    [CreatedOn] DATETIME2 NOT NULL,
    [ExpiresOn] DATETIME2 NOT NULL,
    CONSTRAINT [PK_IdempotencyEntries] PRIMARY KEY ([IdempotencyKey], [RequestName], [Scope])
);
CREATE INDEX [IX_IdempotencyEntries_ExpiresOn] ON [IdempotencyEntries] ([ExpiresOn]);
""";

	private const string PostgreSqlCreate = """
CREATE TABLE "IdempotencyEntries" (
    "IdempotencyKey" VARCHAR(200) NOT NULL,
    "RequestName" VARCHAR(400) NOT NULL,
    "Scope" VARCHAR(200) NOT NULL,
    "StatusCode" INTEGER NOT NULL,
    "ResponseJson" TEXT NULL,
    "CreatedOn" TIMESTAMPTZ NOT NULL,
    "ExpiresOn" TIMESTAMPTZ NOT NULL,
    CONSTRAINT "PK_IdempotencyEntries" PRIMARY KEY ("IdempotencyKey", "RequestName", "Scope")
);
CREATE INDEX "IX_IdempotencyEntries_ExpiresOn" ON "IdempotencyEntries" ("ExpiresOn");
""";

	private const string MySqlCreate = """
CREATE TABLE `IdempotencyEntries` (
    `IdempotencyKey` VARCHAR(200) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    `RequestName` VARCHAR(400) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    `Scope` VARCHAR(200) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    `StatusCode` INT NOT NULL,
    `ResponseJson` LONGTEXT NULL,
    `CreatedOn` DATETIME(6) NOT NULL,
    `ExpiresOn` DATETIME(6) NOT NULL,
    PRIMARY KEY (`IdempotencyKey`, `RequestName`, `Scope`),
    INDEX `IX_IdempotencyEntries_ExpiresOn` (`ExpiresOn`)
);
""";

	private const string OracleCreate = """
BEGIN
    EXECUTE IMMEDIATE 'CREATE TABLE "IdempotencyEntries" ("IdempotencyKey" VARCHAR2(200) NOT NULL, "RequestName" VARCHAR2(400) NOT NULL, "Scope" VARCHAR2(200) NOT NULL, "StatusCode" NUMBER(10) NOT NULL, "ResponseJson" CLOB NULL, "CreatedOn" TIMESTAMP NOT NULL, "ExpiresOn" TIMESTAMP NOT NULL, CONSTRAINT "PK_IdempotencyEntries" PRIMARY KEY ("IdempotencyKey", "RequestName", "Scope"))';
    EXECUTE IMMEDIATE 'CREATE INDEX "IX_IdempotencyEntries_ExpiresOn" ON "IdempotencyEntries" ("ExpiresOn")';
END;
""";

	private const string SqliteCreate = """
CREATE TABLE IF NOT EXISTS "IdempotencyEntries" (
    "IdempotencyKey" TEXT NOT NULL,
    "RequestName" TEXT NOT NULL,
    "Scope" TEXT NOT NULL,
    "StatusCode" INTEGER NOT NULL,
    "ResponseJson" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "ExpiresOn" TEXT NOT NULL,
    PRIMARY KEY ("IdempotencyKey", "RequestName", "Scope")
);
CREATE INDEX IF NOT EXISTS "IX_IdempotencyEntries_ExpiresOn" ON "IdempotencyEntries" ("ExpiresOn");
""";

	/// <summary>Returns the script that creates the table and its expiry index.</summary>
	/// <param name="dialect">The database dialect.</param>
	/// <returns>The script; one command for every dialect (a PL/SQL block on Oracle).</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="dialect"/> is not a known dialect.</exception>
	public static string GetCreateTableScript(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => SqlServerCreate,
		SqlDialect.PostgreSql => PostgreSqlCreate,
		SqlDialect.MySql => MySqlCreate,
		SqlDialect.Oracle => OracleCreate,
		SqlDialect.SQLite => SqliteCreate,
		_ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "Unknown SQL dialect."),
	};

	/// <summary>Returns the script that drops the table when it exists.</summary>
	/// <param name="dialect">The database dialect.</param>
	/// <returns>The script.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="dialect"/> is not a known dialect.</exception>
	public static string GetDropTableScript(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => "DROP TABLE IF EXISTS [IdempotencyEntries];",
		SqlDialect.PostgreSql => "DROP TABLE IF EXISTS \"IdempotencyEntries\";",
		SqlDialect.MySql => "DROP TABLE IF EXISTS `IdempotencyEntries`;",
		SqlDialect.Oracle => "BEGIN EXECUTE IMMEDIATE 'DROP TABLE \"IdempotencyEntries\"'; EXCEPTION WHEN OTHERS THEN IF SQLCODE != -942 THEN RAISE; END IF; END;",
		SqlDialect.SQLite => "DROP TABLE IF EXISTS \"IdempotencyEntries\";",
		_ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "Unknown SQL dialect."),
	};
}
