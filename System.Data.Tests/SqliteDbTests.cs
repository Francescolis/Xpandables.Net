using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

public sealed class SqliteDbTests
{
	[Fact]
	public async Task SqliteDb_RoundTripsARow()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Widgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price TEXT NOT NULL)");
		DataRepository<Widget> widgets = db.Repository<Widget>();

		await widgets.InsertAsync(new Widget { Id = 1, Name = "bolt", Price = 2.5m });
		List<Widget> rows = await widgets.QueryAsync(DataQuery.For<Widget>().Where(w => w.Id == 1).Build()).ToListAsync();

		Widget row = Assert.Single(rows);
		Assert.Equal("bolt", row.Name);
		Assert.Equal(2.5m, row.Price);
	}
}

[Table("Widgets")]
[DataRecord]
public sealed class Widget
{
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public decimal Price { get; set; }
}
