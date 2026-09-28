using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Joins executed against SQLite: self-joins, aliases, and client projections over joined entities.</summary>
public sealed class SqlBuilderJoinExecutionTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Categories (Id INTEGER PRIMARY KEY, ParentId INTEGER NULL, Name TEXT NOT NULL)",
		"INSERT INTO Categories (Id, ParentId, Name) VALUES (1, NULL, 'root'), (2, 1, 'child'), (3, 2, 'grandchild')",
		"CREATE TABLE People (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)",
		"INSERT INTO People (Id, Name) VALUES (1, 'Ann'), (2, 'Bob')",
		"CREATE TABLE Orders (Id INTEGER PRIMARY KEY, PersonId INTEGER NOT NULL, Name TEXT NOT NULL)",
		"INSERT INTO Orders (Id, PersonId, Name) VALUES (10, 1, 'Order-A'), (11, 2, 'Order-B')");

	[Fact]
	public async Task SelfJoin_BindsEachSideToItsAlias()
	{
		await using SqliteDb db = await CreateAsync();
		IDataQuery<Category, Category> query = DataQuery.For<Category>()
			.InnerJoin<Category>((child, parent) => child.ParentId == parent.Id, "par")
			.Build();

		string sql = db.Builder.BuildSelect(query).Sql;
		List<Category> rows = await db.Repository<Category>().QueryAsync(query).ToListAsync();

		Assert.Contains("(t0.\"ParentId\" = par.\"Id\")", sql, StringComparison.Ordinal);
		Assert.Equal([2, 3], rows.Select(r => r.Id).Order());
	}

	[Fact]
	public void JoinAlias_MustBeAnIdentifier() =>
		Assert.Throws<ArgumentException>(() =>
			DataQuery.For<Person>().InnerJoin<Order>((p, o) => p.Id == o.PersonId, "x; DROP TABLE People"));

	[Fact]
	public void JoinAlias_MustBeUnique()
	{
		IDataQuery<Person, Person> query = DataQuery.For<Person>().InnerJoin<Order>((p, o) => p.Id == o.PersonId, "t0").Build();

		Assert.Throws<ArgumentException>(() => new LiteDataSqlBuilder().BuildSelect(query));
	}

	[Fact]
	public async Task ClientJoinProjection_EachEntityReadsItsOwnColumns()
	{
		await using SqliteDb db = await CreateAsync();
		IDataQuery<Person, Tuple<Person, Order>> query = DataQuery.For<Person>()
			.InnerJoin<Order>((p, o) => p.Id == o.PersonId)
			.OrderBy(p => p.Id)
			.Select<Order, Tuple<Person, Order>>((p, o) => Tuple.Create(p, o));

		List<Tuple<Person, Order>> rows = await db.Repository<Person>().QueryAsync(query).ToListAsync();

		Assert.Equal(2, rows.Count);
		Assert.Equal(("Ann", "Order-A"), (rows[0].Item1.Name, rows[0].Item2.Name));
		Assert.Equal((1, 10), (rows[0].Item1.Id, rows[0].Item2.Id));
		Assert.Equal(("Bob", "Order-B"), (rows[1].Item1.Name, rows[1].Item2.Name));
	}
}

[Table("Categories")]
[DataRecord]
public sealed class Category
{
	public int Id { get; set; }

	public int? ParentId { get; set; }

	public string Name { get; set; } = "";
}

[Table("People")]
[DataRecord]
public sealed class Person
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}

[Table("Orders")]
[DataRecord]
public sealed class Order
{
	public int Id { get; set; }

	public int PersonId { get; set; }

	public string Name { get; set; } = "";
}
