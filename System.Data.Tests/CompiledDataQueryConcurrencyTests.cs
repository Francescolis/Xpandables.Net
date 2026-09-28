using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

public sealed class CompiledDataQueryConcurrencyTests
{
	[Fact]
	public async Task SharedCompiledQuery_ManyThreads_NeverThrows()
	{
		var builder = new MsDataSqlBuilder();

		for (int iteration = 0; iteration < 3000; iteration++)
		{
			CompiledDataQuery<SlotRow, int, SlotRow> compiled = DataQuery.Compile<SlotRow, int, SlotRow>(args =>
				DataQuery.For<SlotRow>().Where(r => r.Id > args.Value).Build());
			using var start = new ManualResetEventSlim();

			Task<string>[] workers = [.. Enumerable.Range(0, 32).Select(i => Task.Run(() =>
			{
				start.Wait();
				return compiled.Bind(i).BuildSelect(builder).Sql;
			}))];
			start.Set();
			string[] sql = await Task.WhenAll(workers);

			Assert.Single(sql.Distinct());
		}
	}

	[Fact]
	public void ArithmeticOnSlotOutsideTheTree_Throws()
	{
		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
			DataQuery.Compile<SlotRow, int, int, SlotRow>(args =>
				DataQuery.For<SlotRow>().OrderBy(r => r.Id).Skip(args.Value1 + 1).Take(args.Value2).Build()));

		Assert.Contains("slot 0", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NullNullableSlot_MatchesNullRows()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE SlotRows (Id INTEGER PRIMARY KEY, ParentId INTEGER NULL)",
			"INSERT INTO SlotRows (Id, ParentId) VALUES (1, NULL), (2, 1), (3, NULL)");
		CompiledDataQuery<SlotRow, int?, SlotRow> compiled = DataQuery.Compile<SlotRow, int?, SlotRow>(args =>
			DataQuery.For<SlotRow>().Where(r => r.ParentId == args.Value).Build());
		DataRepository<SlotRow> rows = db.Repository<SlotRow>();

		List<SlotRow> orphans = await rows.QueryAsync(compiled.Bind(null)).ToListAsync();
		List<SlotRow> children = await rows.QueryAsync(compiled.Bind(1)).ToListAsync();

		Assert.Equal([1, 3], orphans.Select(r => r.Id).Order());
		Assert.Equal([2], children.Select(r => r.Id));
	}
}

[Table("SlotRows")]
[DataRecord]
public sealed class SlotRow
{
	public int Id { get; set; }

	public int? ParentId { get; set; }
}
