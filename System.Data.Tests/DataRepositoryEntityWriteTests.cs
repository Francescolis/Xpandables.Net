using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Updating and deleting an entity by its key, with optimistic concurrency.</summary>
public sealed class DataRepositoryEntityWriteTests
{
	[DataRecord]
	[Table("Docs")]
	public sealed class Doc
	{
		[Key]
		public int Id { get; set; }

		public string Title { get; set; } = "";

		[ConcurrencyCheck]
		public int Version { get; set; }
	}

	[DataRecord]
	[Table("Lines")]
	public sealed class Line
	{
		[Key]
		public int A { get; set; }

		[Key]
		public int B { get; set; }

		public string Text { get; set; } = "";
	}

	[DataRecord]
	[Table("Stamped")]
	public sealed class Stamped
	{
		public int Id { get; set; }

		public string Text { get; set; } = "";

		[Timestamp]
		public byte[]? Stamp { get; set; }
	}

	[DataRecord]
	[Table("Keyless")]
	public sealed class Keyless
	{
		public int Code { get; set; }

		public string Text { get; set; } = "";
	}

	private sealed class Recording(List<string> commands) : DataCommandInterceptor
	{
		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			commands.Add(context.CommandText);
			return ValueTask.CompletedTask;
		}
	}

	private static async Task<SqliteDb> CreateAsync()
	{
		SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Docs (Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, Version INTEGER NOT NULL)",
			"CREATE TABLE Lines (A INTEGER NOT NULL, B INTEGER NOT NULL, Text TEXT NOT NULL, PRIMARY KEY (A, B))",
			"CREATE TABLE Stamped (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL, Stamp BLOB NULL)");
		await db.ExecuteAsync("INSERT INTO Docs (Id, Title, Version) VALUES (1, 'one', 0), (2, 'two', 0)");
		return db;
	}

	private static async Task<Doc> LoadAsync(SqliteDb db, int id) =>
		await db.Repository<Doc>().QuerySingleAsync(DataQuery.For<Doc>().Where(d => d.Id == id).Build());

	[Fact] // a limited query cannot be written as a plain DELETE: it would reach every row
	public async Task DeleteByQuery_WithOrderAndTake_IsRejected_AndDeletesNothing()
	{
		await using SqliteDb db = await CreateAsync();

		await Assert.ThrowsAsync<NotSupportedException>(() =>
			db.Repository<Doc>().DeleteAsync(DataQuery.For<Doc>().OrderBy(d => d.Id).Take(1).Build()));

		Assert.Equal(2L, await db.ScalarAsync("SELECT COUNT(*) FROM Docs"));
	}

	[Fact] // same for UPDATE
	public async Task UpdateByQuery_WithTop_IsRejected_AndUpdatesNothing()
	{
		await using SqliteDb db = await CreateAsync();

		await Assert.ThrowsAsync<NotSupportedException>(() =>
			db.Repository<Doc>().UpdateAsync(DataQuery.For<Doc>().Top(1).Build(), DataUpdater.For<Doc>().SetProperty(d => d.Title, "x")));

		Assert.Equal(0L, await db.ScalarAsync("SELECT COUNT(*) FROM Docs WHERE Title = 'x'"));
	}

	[Fact]
	public async Task Update_WritesTheColumnsAndIncrementsTheVersion()
	{
		await using SqliteDb db = await CreateAsync();
		Doc doc = await LoadAsync(db, 1);
		doc.Title = "changed";

		await db.Repository<Doc>().UpdateAsync(doc);

		Doc stored = await LoadAsync(db, 1);
		Assert.Equal(("changed", 1), (stored.Title, stored.Version));
		Assert.Equal(1, doc.Version);
		Assert.Equal("two", (await LoadAsync(db, 2)).Title);
	}

	[Fact]
	public async Task Update_SameInstanceTwice_Succeeds()
	{
		await using SqliteDb db = await CreateAsync();
		Doc doc = await LoadAsync(db, 1);

		doc.Title = "first";
		await db.Repository<Doc>().UpdateAsync(doc);
		doc.Title = "second";
		await db.Repository<Doc>().UpdateAsync(doc);

		Doc stored = await LoadAsync(db, 1);
		Assert.Equal(("second", 2), (stored.Title, stored.Version));
	}

	[Fact]
	public async Task UpdateStaleVersion_ThrowsAndChangesNothing()
	{
		await using SqliteDb db = await CreateAsync();
		Doc mine = await LoadAsync(db, 1);
		Doc theirs = await LoadAsync(db, 1);
		theirs.Title = "theirs";
		await db.Repository<Doc>().UpdateAsync(theirs);

		mine.Title = "mine";
		DBConcurrencyException exception = await Assert.ThrowsAsync<DBConcurrencyException>(() => db.Repository<Doc>().UpdateAsync(mine));

		Assert.Equal("The Doc with key Id=1 was modified or deleted by another user.", exception.Message);
		Doc stored = await LoadAsync(db, 1);
		Assert.Equal(("theirs", 1), (stored.Title, stored.Version));
		Assert.Equal(0, mine.Version);
	}

	[Fact]
	public async Task DeleteMissingRow_Throws()
	{
		await using SqliteDb db = await CreateAsync();

		await Assert.ThrowsAsync<DBConcurrencyException>(() => db.Repository<Doc>().DeleteAsync(new Doc { Id = 99 }));
	}

	[Fact]
	public async Task Delete_RemovesOnlyThatRow()
	{
		await using SqliteDb db = await CreateAsync();

		await db.Repository<Doc>().DeleteAsync(await LoadAsync(db, 1));

		Assert.Equal(1L, await db.ScalarAsync("SELECT COUNT(*) FROM Docs"));
		Assert.Equal(2L, await db.ScalarAsync("SELECT Id FROM Docs"));
	}

	[Fact]
	public async Task DeleteStaleVersion_Throws()
	{
		await using SqliteDb db = await CreateAsync();
		Doc stale = await LoadAsync(db, 1);
		Doc fresh = await LoadAsync(db, 1);
		await db.Repository<Doc>().UpdateAsync(fresh);

		await Assert.ThrowsAsync<DBConcurrencyException>(() => db.Repository<Doc>().DeleteAsync(stale));
		Assert.Equal(2L, await db.ScalarAsync("SELECT COUNT(*) FROM Docs"));
	}

	[Fact]
	public async Task CompositeKey_MatchesOnlyTheFullKey()
	{
		await using SqliteDb db = await CreateAsync();
		await db.ExecuteAsync("INSERT INTO Lines (A, B, Text) VALUES (1, 1, 'x'), (1, 2, 'y')");

		await db.Repository<Line>().DeleteAsync(new Line { A = 1, B = 2 });

		Assert.Equal(1L, await db.ScalarAsync("SELECT COUNT(*) FROM Lines"));
		Assert.Equal(1L, await db.ScalarAsync("SELECT B FROM Lines"));
	}

	[Fact]
	public async Task KeylessType_ThrowsBeforeAnySql()
	{
		await using SqliteDb db = await CreateAsync();
		List<string> commands = [];

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => db.Repository<Keyless>(new Recording(commands)).UpdateAsync(new Keyless { Code = 1 }));

		Assert.Equal("'Keyless' has no key: mark its key properties with [Key] or name one 'Id'.", exception.Message);
		Assert.Empty(commands);
	}

	[Fact]
	public async Task NullToken_ComparesWithIsNull()
	{
		await using SqliteDb db = await CreateAsync();
		await db.ExecuteAsync("INSERT INTO Stamped (Id, Text, Stamp) VALUES (1, 'a', NULL)");

		await db.Repository<Stamped>().UpdateAsync(new Stamped { Id = 1, Text = "b", Stamp = null });

		Assert.Equal("b", await db.ScalarAsync("SELECT Text FROM Stamped"));
	}

	[Fact]
	public async Task EntityWrites_GoThroughTheInterceptorChain()
	{
		await using SqliteDb db = await CreateAsync();
		List<string> commands = [];
		DataRepository<Doc> repository = db.Repository<Doc>(new Recording(commands));

		Doc doc = await LoadAsync(db, 1);
		await repository.UpdateAsync(doc);
		await repository.DeleteAsync(doc);

		Assert.Collection(
			commands,
			update => Assert.StartsWith("UPDATE \"Docs\" SET \"Title\" = @p0, \"Version\" = \"Version\" + 1", update, StringComparison.Ordinal),
			delete => Assert.StartsWith("DELETE FROM \"Docs\" WHERE \"Id\" = @p0 AND \"Version\" = @p1", delete, StringComparison.Ordinal));
	}
}
