using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>
/// The columns the database generates are read back into the entity by the statement that writes it (System.Data review
/// D3c). SQLite's <c>RETURNING</c> reports a stored generated column, so the table computes <c>Upper</c>.
/// </summary>
public sealed class GeneratedColumnReadBackTests
{
	[DataRecord]
	[Table("Stamped")]
	public sealed class Stamped
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int Id { get; set; }

		public string Name { get; set; } = "";

		[ConcurrencyCheck]
		public int Version { get; set; }

		[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
		public string Upper { get; set; } = "";
	}

	[DataRecord]
	[Table("Log")]
	public sealed class LogLine
	{
		public string Text { get; set; } = "";

		[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
		public string Upper { get; set; } = "";
	}

	private static Task<SqliteDb> CreateAsync() =>
		SqliteDb.CreateAsync(
			"CREATE TABLE Stamped (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Version INTEGER NOT NULL, Upper TEXT GENERATED ALWAYS AS (upper(Name)) STORED)");

	private static Task<Stamped> LoadAsync(DataRepository<Stamped> rows, int id) =>
		rows.QuerySingleAsync(DataQuery.For<Stamped>().Where(s => s.Id == id).Build());

	[Fact]
	public async Task Insert_ReadsIdentityAndComputed()
	{
		await using SqliteDb db = await CreateAsync();
		var entity = new Stamped { Name = "a" };

		Assert.Equal(1, await db.Repository<Stamped>().InsertAsync(entity));

		Assert.True(entity.Id > 0);
		Assert.Equal("A", entity.Upper);
	}

	[Fact]
	public async Task Update_ReadsComputed()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Stamped> rows = db.Repository<Stamped>();
		var entity = new Stamped { Name = "a" };
		await rows.InsertAsync(entity);

		entity.Name = "b";
		await rows.UpdateAsync(entity);
		Assert.Equal("B", entity.Upper);
		Assert.Equal(1, entity.Version);

		entity.Name = "c";
		await rows.UpdateAsync(entity);
		Assert.Equal("C", entity.Upper);
		Assert.Equal("C", (await LoadAsync(rows, entity.Id)).Upper);
	}

	[Fact]
	public async Task UpdateStale_Throws_AndLeavesTheEntity()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Stamped> rows = db.Repository<Stamped>();
		var entity = new Stamped { Name = "a" };
		await rows.InsertAsync(entity);
		Stamped theirs = await LoadAsync(rows, entity.Id);
		Stamped mine = await LoadAsync(rows, entity.Id);

		theirs.Name = "x";
		await rows.UpdateAsync(theirs);
		mine.Name = "y";

		await Assert.ThrowsAsync<DBConcurrencyException>(() => rows.UpdateAsync(mine));
		Assert.Equal("A", mine.Upper);
		Assert.Equal(0, mine.Version);
	}

	[Fact]
	public async Task InsertWithIdentity_SetsTheEntity()
	{
		await using SqliteDb db = await CreateAsync();
		var entity = new Stamped { Name = "a" };

		long id = await db.Repository<Stamped>().InsertAsync<long>(entity);

		Assert.Equal(id, entity.Id);
		Assert.Equal("A", entity.Upper);
	}

	[Fact]
	public void NoGeneratedColumns_SqlUnchanged()
	{
		SqlQueryResult result = new LiteDataSqlBuilder().BuildInsert(new GoldenCustomer { Id = 1, Name = "n" });

		Assert.Equal("INSERT INTO \"sales\".\"Customers\" (\"Id\", \"Name\", \"City\") VALUES (@p0, @p1, @p2)", result.Sql);
		Assert.Null(result.GeneratedColumns);
	}

	[Fact]
	public void Statements_NameTheGeneratedColumns()
	{
		var builder = new LiteDataSqlBuilder();
		var entity = new Stamped { Id = 3, Name = "a" };

		SqlQueryResult insert = builder.BuildInsert(entity);
		SqlQueryResult update = builder.BuildUpdateByKey(entity);

		Assert.EndsWith(" RETURNING \"Id\", \"Upper\"", insert.Sql, StringComparison.Ordinal);
		Assert.Equal([0, 3], insert.GeneratedColumns);
		Assert.EndsWith(" RETURNING \"Upper\"", update.Sql, StringComparison.Ordinal);
		Assert.Equal([3], update.GeneratedColumns);
		Assert.Equal(insert.Sql, builder.BuildInsertWithIdentity<Stamped, int>(entity).Sql);
	}

	[Fact]
	public void MySqlKeylessRecord_InsertsWithoutReadingBack()
	{
		var line = new LogLine { Text = "a" };

		SqlQueryResult mySql = new MyDataSqlBuilder().BuildInsert(line);
		SqlQueryResult sqlite = new LiteDataSqlBuilder().BuildInsert(line);

		Assert.Equal("INSERT INTO `Log` (`Text`) VALUES (@p0)", mySql.Sql);
		Assert.Null(mySql.GeneratedColumns);
		Assert.EndsWith(" RETURNING \"Upper\"", sqlite.Sql, StringComparison.Ordinal);
	}
}
