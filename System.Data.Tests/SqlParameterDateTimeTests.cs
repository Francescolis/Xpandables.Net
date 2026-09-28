using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>PostgreSQL types a DateTime by its kind: Npgsql rejects a UTC value for timestamp and a local one for timestamptz.</summary>
public sealed class SqlParameterDateTimeTests
{
	[Theory]
	[InlineData(DateTimeKind.Unspecified, DbType.DateTime2)]
	[InlineData(DateTimeKind.Local, DbType.DateTime2)]
	[InlineData(DateTimeKind.Utc, DbType.DateTime)]
	public void PostgreSql_DateTime_IsTypedByItsKind(DateTimeKind kind, DbType expected)
	{
		using var command = new SqliteCommand();
		var query = new SqlQueryResult("SELECT 1", [new SqlParameter { Name = "p0", Value = new DateTime(2024, 1, 1, 10, 0, 0, kind) }]);

		query.ApplyParameters(command, SqlDialect.PostgreSql);

		Assert.Equal(expected, command.Parameters[0].DbType);
	}
}
