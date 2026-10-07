using System.Events.Data.Scripts;

using Npgsql;

namespace Social.Api.Persistence;

/// <summary>Creates the event tables and the read tables at startup (idempotent).</summary>
internal static class Schema
{
	private const string ReadTables = """
		CREATE SCHEMA IF NOT EXISTS "Social";
		CREATE TABLE IF NOT EXISTS "Social"."Users" (
			"Id" uuid PRIMARY KEY, "Name" text NOT NULL, "Email" text NOT NULL, "BirthDate" date NOT NULL,
			"PasswordHash" text NOT NULL, "RegisteredOn" timestamptz NOT NULL);
		CREATE UNIQUE INDEX IF NOT EXISTS "UX_Users_Email" ON "Social"."Users" ("Email");
		CREATE TABLE IF NOT EXISTS "Social"."Friendships" (
			"UserLow" uuid NOT NULL, "UserHigh" uuid NOT NULL, "Status" text NOT NULL, "RequestedBy" uuid NULL,
			"UpdatedOn" timestamptz NOT NULL, PRIMARY KEY ("UserLow", "UserHigh"));
		CREATE INDEX IF NOT EXISTS "IX_Friendships_UserHigh" ON "Social"."Friendships" ("UserHigh");
		CREATE TABLE IF NOT EXISTS "Social"."Blocks" (
			"BlockerId" uuid NOT NULL, "BlockedId" uuid NOT NULL, PRIMARY KEY ("BlockerId", "BlockedId"));
		CREATE INDEX IF NOT EXISTS "IX_Blocks_BlockedId" ON "Social"."Blocks" ("BlockedId");
		CREATE TABLE IF NOT EXISTS "Social"."Notifications" (
			"Id" uuid PRIMARY KEY, "UserId" uuid NOT NULL, "Kind" text NOT NULL, "OtherUserId" uuid NOT NULL,
			"OtherUserName" text NOT NULL, "OccurredOn" timestamptz NOT NULL, "ReadOn" timestamptz NULL);
		ALTER TABLE "Social"."Notifications" ADD COLUMN IF NOT EXISTS "DeliveredOn" timestamptz NULL;
		CREATE INDEX IF NOT EXISTS "IX_Notifications_UserId_Id" ON "Social"."Notifications" ("UserId", "Id");
		""";

	public static async Task EnsureAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
	{
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
		await using NpgsqlCommand command = connection.CreateCommand();
		command.CommandText = EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript() + ReadTables;
		_ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
	}
}
