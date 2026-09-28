using System.ComponentModel.DataAnnotations.Schema;

using Npgsql;

using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>A user-built provider data source backs the connection factory.</summary>
public sealed class DataSourceTests(PostgreSqlFixture db) : IClassFixture<PostgreSqlFixture>
{
	[Fact]
	public async Task NpgsqlDataSource_BackedFactory_RunsARepository()
	{
		await db.RecreateAsync("Pets", "CREATE TABLE \"Pets\" (\"Id\" integer PRIMARY KEY, \"Name\" text NOT NULL)");
		await using NpgsqlDataSource dataSource = NpgsqlDataSource.Create(db.FullConnectionString);
		using var factory = new DataConnectionFactory(dataSource, SqlDialect.PostgreSql);
		await using IDataConnectionScope scope = await new DataConnectionScopeFactory(factory).CreateScopeAsync();
		using var repository = new DataRepository<Pet>(scope, new DataSqlServiceAccessor(new PostgreDataSqlBuilder(), new DataSqlMapper()));

		await repository.InsertAsync(new Pet { Id = 1, Name = "Rex" });
		Pet pet = await repository.QuerySingleAsync(DataQuery.For<Pet>().Where(p => p.Id == 1).Build());

		Assert.Equal("Rex", pet.Name);
	}
}

[Table("Pets")]
[DataRecord]
public sealed class Pet
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
