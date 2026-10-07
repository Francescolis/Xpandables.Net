using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>SqlFunctions.Scalar: the single value of a subquery in a predicate, or a fallback when it has none.</summary>
public sealed class SqlScalarSubqueryTests
{
	private static async Task<SqliteDb> CreateAsync()
	{
		SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)",
			"CREATE TABLE Tags (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL UNIQUE)");
		await db.ExecuteAsync("INSERT INTO Notes VALUES (1, 'a'), (2, 'b'), (3, 'c')");
		await db.ExecuteAsync("INSERT INTO Tags VALUES (1, 'x'), (2, 'y')");
		return db;
	}

	[Theory]
	[InlineData("x", new[] { 2, 3 })]
	[InlineData("y", new[] { 3 })]
	[InlineData("none", new[] { 1, 2, 3 })]
	public async Task Scalar_TheSubquerysValue_OrTheFallbackWhenItHasNone(string name, int[] expected)
	{
		await using SqliteDb db = await CreateAsync();
		IDataQuery<Tag, int> highest = DataQuery.For<Tag>().Where(t => t.Name == name).Select(t => SqlFunctions.Max(t.Id));

		List<int> ids = await db.Repository<Note>()
			.QueryAsync(DataQuery.For<Note>().Where(n => n.Id > SqlFunctions.Scalar(highest, 0)).OrderBy(n => n.Id).Select(n => n.Id))
			.ToListAsync();

		Assert.Equal(expected, ids);
	}

	[Theory]
	[InlineData("x", new[] { 2, 3 })]
	[InlineData("none", new[] { 1, 2, 3 })]
	public async Task Scalar_InACompiledQuery_TheSubqueryTakesTheArguments(string name, int[] expected)
	{
		await using SqliteDb db = await CreateAsync();
		CompiledDataQuery<Note, string, int> after = DataQuery.Compile<Note, string, int>(args =>
		{
			IDataQuery<Tag, int> highest = DataQuery.For<Tag>().Where(t => t.Name == args.Value).Select(t => SqlFunctions.Max(t.Id));
			return DataQuery.For<Note>().Where(n => n.Id > SqlFunctions.Scalar(highest, 0)).OrderBy(n => n.Id).Select(n => n.Id);
		});

		List<int> ids = await db.Repository<Note>().QueryAsync(after.Bind(name)).ToListAsync();

		Assert.Equal(expected, ids);
	}

	[Fact]
	public async Task Scalar_SubqueryParameters_AreTheirOwn()
	{
		await using SqliteDb db = await CreateAsync();
		IDataQuery<Tag, int> highest = DataQuery.For<Tag>().Where(t => t.Name == "y").Select(t => SqlFunctions.Max(t.Id));

		List<string> texts = await db.Repository<Note>()
			.QueryAsync(DataQuery.For<Note>().Where(n => n.Text != "c" && n.Id >= SqlFunctions.Scalar(highest, 0)).Select(n => n.Text))
			.ToListAsync();

		Assert.Equal(["b"], texts);
	}
}
