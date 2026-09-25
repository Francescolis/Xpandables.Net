using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>
/// A client-side selector reads only some of its entity's columns: the SQL selects those, unless the entity needs
/// more to be created or the selector needs it whole.
/// </summary>
public sealed class ClientProjectionColumnsTests
{
	private readonly MsDataSqlBuilder _builder = new();

	[Fact]
	public void TheColumnsTheSelectorReads_AreTheOnlyOnesSelected()
	{
		string sql = Select(DataQuery.For<WideEntity>().Select(e => new Summary(e.Id, Shout(e.Name))));

		Assert.Contains("t0.[Id]", sql, StringComparison.Ordinal);
		Assert.Contains("t0.[Name]", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("t0.[Notes]", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("t0.[Amount]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AColumnRenamedByItsAttribute_IsSelectedByItsColumnName()
	{
		string sql = Select(DataQuery.For<WideEntity>().Select(e => Shout(e.Label)));

		Assert.Contains("t0.[label_text]", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("t0.[Name]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AnEntityUsedAsAWhole_KeepsEveryColumn()
	{
		string sql = Select(DataQuery.For<WideEntity>().Select(e => Describe(e)));

		Assert.Contains("t0.[Notes]", sql, StringComparison.Ordinal);
		Assert.Contains("t0.[Amount]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AComputedProperty_KeepsEveryColumn()
	{
		string sql = Select(DataQuery.For<WideEntity>().Select(e => Shout(e.Display)));

		Assert.Contains("t0.[Name]", sql, StringComparison.Ordinal);
		Assert.Contains("t0.[Notes]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AnEntityCreatedThroughItsConstructor_KeepsEveryColumn()
	{
		string sql = Select(DataQuery.For<PositionalEntity>().Select(e => Shout(e.Name)));

		Assert.Contains("t0.[Id]", sql, StringComparison.Ordinal);
		Assert.Contains("t0.[Name]", sql, StringComparison.Ordinal);
		Assert.Contains("t0.[Amount]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AServerSelector_IsUnchanged()
	{
		string sql = Select(DataQuery.For<WideEntity>().Select(e => new Summary(e.Id, e.Name)));

		Assert.Contains("t0.[Id]", sql, StringComparison.Ordinal);
		Assert.DoesNotContain("t0.[Notes]", sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ANarrowedProjection_ReadsItsRowsBack()
	{
		await using SqliteConnection connection = new("Data Source=:memory:");
		await connection.OpenAsync();
		await using (DbCommand create = connection.CreateCommand())
		{
			create.CommandText =
				"CREATE TABLE WideEntity (Id INTEGER, Name TEXT, Notes TEXT, Amount NUMERIC, label_text TEXT);" +
				"INSERT INTO WideEntity VALUES (1, 'ann', 'n1', 2.5, 'l1'), (2, 'bob', 'n2', 3.5, 'l2');";
			_ = await create.ExecuteNonQueryAsync();
		}

		await using DataConnectionScope scope = new(connection, SqlDialect.SQLite);
		await using DataRepository<WideEntity> repository = new(scope, new DataSqlServiceAccessor(new LiteDataSqlBuilder(), new DataSqlMapper()));

		List<Summary> summaries = [];
		await foreach (Summary summary in repository.QueryAsync(
			DataQuery.For<WideEntity>().OrderBy(e => e.Id).Select(e => new Summary(e.Id, Shout(e.Name) + Shout(e.Label)))))
		{
			summaries.Add(summary);
		}

		Assert.Equal([new Summary(1, "ANNL1"), new Summary(2, "BOBL2")], summaries);
	}

	private string Select<TResult>(DataQuery<WideEntity, TResult> query) => _builder.BuildSelect(query).Sql;

	private string Select<TResult>(DataQuery<PositionalEntity, TResult> query) => _builder.BuildSelect(query).Sql;

	private static string Shout(string? value) => value?.ToUpperInvariant() ?? string.Empty;

	private static string Describe(WideEntity entity) => $"{entity.Id}:{entity.Notes}";

	public sealed record Summary(int Id, string? Name);

	public sealed class WideEntity
	{
		public int Id { get; set; }

		public string? Name { get; set; }

		public string? Notes { get; set; }

		public decimal Amount { get; set; }

		[Column("label_text")]
		public string? Label { get; set; }

		[NotMapped]
		public string Display => $"{Name} ({Notes})";
	}

	public sealed record PositionalEntity(int Id, string? Name, decimal Amount);
}
