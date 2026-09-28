using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Projections are read from the selector alone: anonymous types and DTOs need no declaration.</summary>
public sealed class DataProjectionTests
{
	public sealed class NoteDto(int id)
	{
		public int Id { get; } = id;

		public string Text { get; set; } = "";
	}

	public sealed class NotePair(int key, string value)
	{
		public int Key { get; } = key;

		public string Value { get; } = value;
	}

	private static async Task<SqliteDb> CreateAsync()
	{
		SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)");
		await db.ExecuteAsync("INSERT INTO Notes (Id, Text) VALUES (1, 'a'), (2, 'b')");
		return db;
	}

	private static string Format(Note note) => $"{note.Id}:{note.Text}";

	[Fact]
	public async Task ServerProjection_AnonymousType()
	{
		await using SqliteDb db = await CreateAsync();
		var query = DataQuery.For<Note>().OrderBy(n => n.Id).Select(n => new { n.Id, Upper = n.Text });
		Assert.Equal(SelectorEvaluation.Server, query.SelectorEvaluation);

		var rows = await db.Repository<Note>().QueryAsync(query).ToListAsync();

		Assert.Equal([(1, "a"), (2, "b")], rows.Select(row => (row.Id, row.Upper)));
	}

	[Fact]
	public async Task ServerProjection_DtoWithConstructorAndInitializer()
	{
		await using SqliteDb db = await CreateAsync();
		DataQuery<Note, NoteDto> query = DataQuery.For<Note>().OrderBy(n => n.Id).Select(n => new NoteDto(n.Id) { Text = n.Text });
		Assert.Equal(SelectorEvaluation.Server, query.SelectorEvaluation);

		List<NoteDto> rows = await db.Repository<Note>().QueryAsync(query).ToListAsync();

		Assert.Equal([(1, "a"), (2, "b")], rows.Select(row => (row.Id, row.Text)));
	}

	[Fact]
	public async Task ServerProjection_ConstructorWithoutMembers()
	{
		await using SqliteDb db = await CreateAsync();
		DataQuery<Note, NotePair> query = DataQuery.For<Note>().OrderBy(n => n.Id).Select(n => new NotePair(n.Id, n.Text));
		Assert.Equal(SelectorEvaluation.Server, query.SelectorEvaluation);

		List<NotePair> rows = await db.Repository<Note>().QueryAsync(query).ToListAsync();

		Assert.Equal([(1, "a"), (2, "b")], rows.Select(row => (row.Key, row.Value)));
	}

	[Fact]
	public async Task EntityArgument_IsEvaluatedOnTheClient()
	{
		await using SqliteDb db = await CreateAsync();
		var query = DataQuery.For<Note>().OrderBy(n => n.Id).Select(n => new { Note = n, n.Id });
		Assert.Equal(SelectorEvaluation.Client, query.SelectorEvaluation);

		var rows = await db.Repository<Note>().QueryAsync(query).ToListAsync();

		Assert.Equal([(1, "a", 1), (2, "b", 2)], rows.Select(row => (row.Note.Id, row.Note.Text, row.Id)));
	}

	[Fact]
	public async Task ClientProjection_MethodCall()
	{
		await using SqliteDb db = await CreateAsync();
		DataQuery<Note, string> query = DataQuery.For<Note>().OrderBy(n => n.Id).Select(n => Format(n));
		Assert.Equal(SelectorEvaluation.Client, query.SelectorEvaluation);

		List<string> rows = await db.Repository<Note>().QueryAsync(query).ToListAsync();

		Assert.Equal(["1:a", "2:b"], rows);
	}
}
