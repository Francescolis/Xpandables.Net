using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Several queries, of any entity, read at once: each result is read back by its query.</summary>
public sealed class DataMultipleResultsTests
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

	[Fact]
	public async Task QueryAsync_SeveralQueries_ReadsEachOne_WhateverItsEntity()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();
		IDataQuery<Note, string> texts = DataQuery.For<Note>().Where(n => n.Id > 1).OrderBy(n => n.Id).Select(n => n.Text);
		IDataQuery<Tag, Tag> tags = DataQuery.For<Tag>().OrderBy(t => t.Id).Build();
		IDataQuery<Note, Note> none = DataQuery.For<Note>().Where(n => n.Id > 10).Build();

		DataResults results = await notes.QueryAsync(CancellationToken.None, texts, tags, none);

		Assert.Equal(["b", "c"], results.Of(texts));
		Assert.Equal(["x", "y"], results.Of(tags).Select(t => t.Name));
		Assert.Empty(results.Of(none));
	}

	[Fact]
	public async Task QueryAsync_FewerThanTwoQueries_Throws()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		await Assert.ThrowsAsync<ArgumentException>(() => notes.QueryAsync(CancellationToken.None));
		await Assert.ThrowsAsync<ArgumentException>(() => notes.QueryAsync(CancellationToken.None, DataQuery.For<Note>().Build()));
	}

	[Fact]
	public async Task QueryAsync_ANullQuery_OrOneTwice_Throws()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();
		IDataQuery<Note, Note> all = DataQuery.For<Note>().Build();

		await Assert.ThrowsAsync<ArgumentNullException>(() => notes.QueryAsync(CancellationToken.None, all, null!));
		await Assert.ThrowsAsync<ArgumentException>(() => notes.QueryAsync(CancellationToken.None, all, all));
	}

	[Fact]
	public async Task Of_AQueryNotRead_Throws()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Note> notes = db.Repository<Note>();

		DataResults results = await notes.QueryAsync(CancellationToken.None, DataQuery.For<Note>().Build(), DataQuery.For<Tag>().Build());

		Assert.Throws<ArgumentException>(() => results.Of(DataQuery.For<Note>().Build()));
	}
}
