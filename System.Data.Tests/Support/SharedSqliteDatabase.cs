using Microsoft.Data.Sqlite;

namespace System.Data.Tests.Support;

/// <summary>A named in-memory SQLite database that several connections share while the keeper connection is open.</summary>
internal sealed class SharedSqliteDatabase : IDisposable
{
	private readonly SqliteConnection _keeper;

	public SharedSqliteDatabase()
	{
		DbProviders.RegisterIfNotExists("Microsoft.Data.Sqlite", SqliteFactory.Instance);
		ConnectionString = $"Data Source=d2-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
		_keeper = new SqliteConnection(ConnectionString);
		_keeper.Open();
		using SqliteCommand create = _keeper.CreateCommand();
		create.CommandText = "CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)";
		create.ExecuteNonQuery();
	}

	public string ConnectionString { get; }

	public long Count()
	{
		using SqliteCommand count = _keeper.CreateCommand();
		count.CommandText = "SELECT COUNT(*) FROM Notes";
		return (long)count.ExecuteScalar()!;
	}

	public void Dispose() => _keeper.Dispose();
}
