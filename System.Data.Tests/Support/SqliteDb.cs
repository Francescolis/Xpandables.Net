using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests.Support;

/// <summary>
/// An in-memory SQLite database for tests that execute the generated SQL: the connection stays open for the
/// lifetime of the instance (an in-memory database lives as long as its connection).
/// </summary>
[RequiresUnreferencedCode("Test helper over the reflection mapper.")]
[RequiresDynamicCode("Test helper over the reflection mapper.")]
internal sealed class SqliteDb : IAsyncDisposable
{
	private SqliteDb(SqliteConnection connection, DataSqlBuilder? builder)
	{
		Connection = connection;
		Builder = builder ?? new LiteDataSqlBuilder();
		Scope = new DataConnectionScope(connection, SqlDialect.SQLite);
		Accessor = new DataSqlServiceAccessor(Builder, Mapper);
	}

	public SqliteConnection Connection { get; }

	public IDataConnectionScope Scope { get; }

	public DataSqlBuilder Builder { get; }

	public DataSqlMapper Mapper { get; } = new();

	public IDataSqlServiceAccessor Accessor { get; }

	/// <summary>Opens a new in-memory database and runs the DDL statements.</summary>
	public static Task<SqliteDb> CreateAsync(params string[] ddl) => CreateAsync(null, ddl);

	/// <summary>Opens a new in-memory database whose repositories write with <paramref name="builder"/>, and runs the DDL statements.</summary>
	public static async Task<SqliteDb> CreateAsync(DataSqlBuilder? builder, params string[] ddl)
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);

		var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		var db = new SqliteDb(connection, builder);

		foreach (string statement in ddl)
		{
			await db.ExecuteAsync(statement);
		}

		return db;
	}

	/// <summary>A repository over the shared scope (the database owns the scope).</summary>
	public DataRepository<T> Repository<T>(IDataCommandInterceptor? interceptor = null)
		where T : class => new(Scope, Accessor, interceptor);

	public async Task<int> ExecuteAsync(string sql)
	{
		await using SqliteCommand command = Connection.CreateCommand();
		command.CommandText = sql;
		return await command.ExecuteNonQueryAsync();
	}

	public async Task<object?> ScalarAsync(string sql)
	{
		await using SqliteCommand command = Connection.CreateCommand();
		command.CommandText = sql;
		object? value = await command.ExecuteScalarAsync();
		return value is DBNull ? null : value;
	}

	/// <summary>Executes a built query and maps each row with <paramref name="map"/>.</summary>
	public async Task<List<T>> QueryAsync<T>(SqlQueryResult sql, Func<DbDataReader, T> map)
	{
		await using DbCommand command = Scope.CreateCommand(sql);
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		List<T> rows = [];
		while (await reader.ReadAsync())
		{
			rows.Add(map(reader));
		}

		return rows;
	}

	public async ValueTask DisposeAsync()
	{
		await Scope.DisposeAsync();
		await Connection.DisposeAsync();
	}
}
