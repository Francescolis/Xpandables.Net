using System.ComponentModel.DataAnnotations.Schema;
using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>Tests that run unchanged on every containerized dialect.</summary>
public abstract class DialectTests<TFixture>(TFixture db) : IClassFixture<TFixture>
	where TFixture : DatabaseFixture
{
	protected TFixture Db { get; } = db;

	[Fact]
	public async Task RoundTrip_Works()
	{
		DialectDdl t = Db.Ddl;
		Func<string, string> q = Db.Q;
		await Db.RecreateAsync("Samples", $"CREATE TABLE {q("Samples")} ({q("Id")} {t.Int} PRIMARY KEY, {q("Name")} {t.Text} NOT NULL, {q("Price")} {t.Decimal} NOT NULL, {q("Created")} {t.DateTime} NOT NULL, {q("Token")} {t.Guid} NOT NULL, {q("Active")} {t.Bool} NOT NULL, {q("Parent")} {t.Int} NULL)");
		DataRepository<Sample> samples = Db.Repository<Sample>();
		var sample = new Sample
		{
			Id = 1,
			Name = "bolt",
			Price = 12.5m,
			Created = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc),
			Token = Guid.Parse("8c4d7f6e-1f2a-4b3c-9d8e-7f6a5b4c3d2e"),
			Active = true,
			Parent = null,
		};

		await samples.InsertAsync(sample);
		List<Sample> rows = await samples.QueryAsync(DataQuery.For<Sample>().Where(s => s.Id == 1).Build()).ToListAsync();

		Sample row = Assert.Single(rows);
		Assert.Equal(sample.Name, row.Name);
		Assert.Equal(sample.Price, row.Price);
		Assert.Equal(sample.Created, row.Created);
		Assert.Equal(sample.Token, row.Token);
		Assert.True(row.Active);
		Assert.Null(row.Parent);
	}
}

public sealed class PostgreSqlTests(PostgreSqlFixture db) : DialectTests<PostgreSqlFixture>(db);

public sealed class MySqlTests(MySqlFixture db) : DialectTests<MySqlFixture>(db);

public sealed class SqlServerTests(SqlServerFixture db) : DialectTests<SqlServerFixture>(db);

[Table("Samples")]
public sealed class Sample
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public decimal Price { get; set; }

	public DateTime Created { get; set; }

	public Guid Token { get; set; }

	public bool Active { get; set; }

	public int? Parent { get; set; }
}
