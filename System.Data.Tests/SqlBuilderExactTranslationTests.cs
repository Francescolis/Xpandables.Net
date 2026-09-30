using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>Rule X1: an expression is translated exactly, or the builder throws.</summary>
public sealed class SqlBuilderExactTranslationTests
{
	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Labels (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL, Status INTEGER NOT NULL)",
		"INSERT INTO Labels (Id, Text, Status) VALUES (1, 'xxabcyy', 1), (2, 'ABC', 0)");

	private static Task<List<Label>> QueryAsync(SqliteDb db, IDataQuery<Label, Label> query) =>
		db.Repository<Label>().QueryAsync(query).ToListAsync().AsTask();

	[Fact]
	public async Task TrimChars_Translated_OnSqlite()
	{
		await using SqliteDb db = await CreateAsync();

		List<Label> rows = await QueryAsync(db, DataQuery.For<Label>().Where(l => l.Text.Trim('x', 'y') == "abc").Build());

		Assert.Equal([1], rows.Select(r => r.Id));
	}

	[Fact]
	public void TrimChars_Translated_PerDialect()
	{
		IDataQuery<Label, Label> query = DataQuery.For<Label>().Where(l => l.Text.Trim('x', 'y') == "abc").Build();

		Assert.Contains("TRIM(@p0 FROM t0.[Text])", new MsDataSqlBuilder().BuildSelect(query).Sql, StringComparison.Ordinal);
		Assert.Contains("BTRIM(t0.\"Text\", @p0)", new PostgreDataSqlBuilder().BuildSelect(query).Sql, StringComparison.Ordinal);
		Assert.Contains("LTRIM(RTRIM(t0.\"Text\", :p0), :p1)", new OracleDataSqlBuilder().BuildSelect(query).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void TrimManyChars_OnMySql_Throws()
	{
		IDataQuery<Label, Label> query = DataQuery.For<Label>().Where(l => l.Text.Trim('x', 'y') == "abc").Build();

		Assert.Throws<NotSupportedException>(() => new MyDataSqlBuilder().BuildSelect(query));
	}

	[Fact]
	public async Task StringComparisonFromVariable_IsHonoured()
	{
		await using SqliteDb db = await CreateAsync();
		StringComparison comparison = StringComparison.OrdinalIgnoreCase;

		List<Label> rows = await QueryAsync(db, DataQuery.For<Label>().Where(l => l.Text.Contains("abc", comparison)).Build());

		Assert.Equal([1, 2], rows.Select(r => r.Id).Order());
	}

	[Fact]
	public async Task EnumToStringComparison_ComparesTheEnumValue()
	{
		await using SqliteDb db = await CreateAsync();

		List<Label> active = await QueryAsync(db, DataQuery.For<Label>().Where(l => l.Status.ToString() == "Active").Build());
		List<Label> none = await QueryAsync(db, DataQuery.For<Label>().Where(l => l.Status.ToString() == "Bogus").Build());

		Assert.Equal([1], active.Select(r => r.Id));
		Assert.Empty(none);
	}

	[Fact]
	public void IndexOfWithStart_Throws()
	{
		NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Label>().Where(l => l.Text.IndexOf("a", 2) > 0).Build()));

		Assert.Contains("IndexOf", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void RoundToEven_Throws_AndAwayFromZero_Translates()
	{
		var builder = new LiteDataSqlBuilder();

		NotSupportedException toEven = Assert.Throws<NotSupportedException>(() =>
			builder.BuildSelect(DataQuery.For<Label>().Where(l => Math.Round((double)l.Id) > 1).Build()));
		Assert.Throws<NotSupportedException>(() =>
			builder.BuildSelect(DataQuery.For<Label>().Where(l => Math.Round((double)l.Id, MidpointRounding.ToZero) > 1).Build()));
		string sql = builder.BuildSelect(DataQuery.For<Label>().Where(l => Math.Round((decimal)l.Id, MidpointRounding.AwayFromZero) > 1).Build()).Sql;

		Assert.Contains("Round", toEven.Message, StringComparison.Ordinal);
		Assert.Contains("ROUND(", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Options_InvalidBatchSizes_Rejected()
	{
		var services = new ServiceCollection();
		services.AddXDataSqlBuilderOptions(options => options.InClauseBatchSize = 0);
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<DataSqlBuilderOptions>());
		Assert.Throws<ArgumentOutOfRangeException>(() => new LiteDataSqlBuilder(new DataSqlBuilderOptions { CollectionParameterThreshold = 0 }));
	}

	[Fact]
	public void ExistsString_FromVariable_Throws()
	{
		string subquery = "SELECT 1";

		Assert.Throws<NotSupportedException>(() =>
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Label>().Where(l => SqlFunctions.Exists(subquery)).Build()));
	}

	[Fact]
	public void MySqlLikeEscape_IsTerminated()
	{
		string sql = new MyDataSqlBuilder().BuildSelect(DataQuery.For<Label>().Where(l => SqlFunctions.Like(l.Text, "a!%", "\\")).Build()).Sql;

		Assert.Contains("ESCAPE '\\\\'", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void LongArithmeticChain_TranslatesWithinBudget()
	{
		var builder = new LiteDataSqlBuilder();
		_ = builder.BuildSelect(Chain(50));

		// Each level of the chain copies the text of its left operand, so the SQL text alone costs a few milliseconds
		// at 2000 terms; walking every subtree at every node, as before, cost about 200 ms. The best of three runs
		// keeps a parallel test run from skewing the measure.
		TimeSpan best = Enumerable.Range(0, 3).Select(run =>
		{
			IDataQuery<Label, Label> query = Chain(2000);
			long start = Stopwatch.GetTimestamp();
			_ = builder.BuildSelect(query);
			return Stopwatch.GetElapsedTime(start);
		}).Min();

		Assert.True(best < TimeSpan.FromMilliseconds(100), $"2000 terms: {best.TotalMilliseconds} ms");
	}

	private static IDataQuery<Label, Label> Chain(int terms)
	{
		System.Linq.Expressions.ParameterExpression label = System.Linq.Expressions.Expression.Parameter(typeof(Label), "l");
		System.Linq.Expressions.Expression body = System.Linq.Expressions.Expression.Property(label, nameof(Label.Id));
		for (int i = 0; i < terms; i++)
		{
			body = System.Linq.Expressions.Expression.Add(body, System.Linq.Expressions.Expression.Property(label, nameof(Label.Id)));
		}

		var predicate = System.Linq.Expressions.Expression.Lambda<Func<Label, bool>>(
			System.Linq.Expressions.Expression.GreaterThan(body, System.Linq.Expressions.Expression.Constant(0)), label);
		return DataQuery.For<Label>().Where(predicate).Build();
	}
}

public enum LabelStatus
{
	Draft,
	Active,
}

[Table("Labels")]
[DataRecord]
public sealed class Label
{
	public int Id { get; set; }

	public string Text { get; set; } = "";

	public LabelStatus Status { get; set; }
}
