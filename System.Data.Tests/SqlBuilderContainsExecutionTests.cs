using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Executes collection <c>Contains</c> translations against SQLite.</summary>
public sealed class SqlBuilderContainsExecutionTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Tickets (Id INTEGER PRIMARY KEY, Status INTEGER NOT NULL, ParentId INTEGER NULL)",
		"INSERT INTO Tickets (Id, Status, ParentId) VALUES (1, 0, NULL), (2, 1, 1), (3, 1, NULL), (4, 2, 2)");

	[Fact]
	public async Task EnumArrayContains_Translates()
	{
		await using SqliteDb db = await CreateAsync();
		TicketStatus[] statuses = [TicketStatus.Active];

		List<Ticket> rows = await db.Repository<Ticket>()
			.QueryAsync(DataQuery.For<Ticket>().Where(t => statuses.Contains(t.Status)).Build()).ToListAsync();

		Assert.Equal([2, 3], rows.Select(r => r.Id).Order());
	}

	[Fact]
	public async Task NullableIntArrayContains_Translates()
	{
		await using SqliteDb db = await CreateAsync();
		int?[] parents = [2];

		List<Ticket> rows = await db.Repository<Ticket>()
			.QueryAsync(DataQuery.For<Ticket>().Where(t => parents.Contains(t.ParentId)).Build()).ToListAsync();

		Assert.Equal([4], rows.Select(r => r.Id));
	}

	[Fact]
	public async Task ListWithNull_MatchesNullRows()
	{
		await using SqliteDb db = await CreateAsync();
		List<int?> parents = [null, 1];

		List<Ticket> rows = await db.Repository<Ticket>()
			.QueryAsync(DataQuery.For<Ticket>().Where(t => parents.Contains(t.ParentId)).Build()).ToListAsync();

		Assert.Equal([1, 2, 3], rows.Select(r => r.Id).Order());
	}

	[Fact]
	public async Task NotContainsWithNull_ExcludesNullRows()
	{
		await using SqliteDb db = await CreateAsync();
		List<int?> parents = [null, 1];

		List<Ticket> rows = await db.Repository<Ticket>()
			.QueryAsync(DataQuery.For<Ticket>().Where(t => !parents.Contains(t.ParentId)).Build()).ToListAsync();

		Assert.Equal([4], rows.Select(r => r.Id));
	}
}

public enum TicketStatus
{
	Open,
	Active,
	Closed,
}

[Table("Tickets")]
[DataRecord]
public sealed class Ticket
{
	public int Id { get; set; }

	public TicketStatus Status { get; set; }

	public int? ParentId { get; set; }
}
