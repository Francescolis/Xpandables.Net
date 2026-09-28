using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>Optimistic concurrency on a database-written row version (SQL Server rowversion).</summary>
public sealed class EntityConcurrencyTests(SqlServerFixture db) : IClassFixture<SqlServerFixture>
{
	[DataRecord]
	[Table("RvStamped")]
	public sealed class RvStamped
	{
		public int Id { get; set; }

		public string Name { get; set; } = "";

		[Timestamp]
		public byte[]? Stamp { get; set; }
	}

	[Fact]
	public async Task RowVersion_StaleUpdateThrows()
	{
		await db.RecreateAsync("RvStamped", "CREATE TABLE [RvStamped] ([Id] int PRIMARY KEY, [Name] nvarchar(50) NOT NULL, [Stamp] rowversion)");
		DataRepository<RvStamped> stamped = db.Repository<RvStamped>();
		await stamped.InsertAsync(new RvStamped { Id = 1, Name = "a" });
		IDataQuery<RvStamped, RvStamped> byId = DataQuery.For<RvStamped>().Where(r => r.Id == 1).Build();
		RvStamped mine = await stamped.QuerySingleAsync(byId);
		RvStamped theirs = await stamped.QuerySingleAsync(byId);

		theirs.Name = "b";
		await stamped.UpdateAsync(theirs);
		mine.Name = "c";

		await Assert.ThrowsAsync<DBConcurrencyException>(() => stamped.UpdateAsync(mine));
		Assert.Equal("b", (await stamped.QuerySingleAsync(byId)).Name);
	}
}
