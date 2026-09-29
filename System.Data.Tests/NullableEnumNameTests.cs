using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;

using System.Data.Tests.Support;

namespace System.Data.Tests;

[DataRecord]
[Table("Reviews")]
public sealed class ReviewRow
{
	public int Id { get; set; }

	public GoldenStatus? Review { get; set; }
}

/// <summary>
/// Under <see cref="NullSemantics.CSharp"/>, a nullable enum compared through <c>ToString()</c> matches what C# returns: a
/// null <see cref="Nullable{T}"/> gives <c>""</c> (System.Data review D3b, spec Section 4).
/// </summary>
public sealed class NullableEnumNameTests
{
	private static string Q(string dialect, string name) =>
		$"t0.{SqlDialectDefinitionOf(dialect).QuoteIdentifier(name)}";

	private static SqlDialectDefinition SqlDialectDefinitionOf(string dialect) =>
		((DataSqlBuilder)SqlGoldenTests.Create(dialect, null)).Definition;

	private static SqlQueryResult Build(string dialect, NullSemantics semantics, Expression<Func<GoldenOrder, bool>> predicate) =>
		SqlGoldenTests.Create(dialect, new DataSqlBuilderOptions { NullSemantics = semantics })
			.BuildSelect(DataQuery.For<GoldenOrder>().Where(predicate).Select(o => o.Id));

	private static string Where(SqlQueryResult result) =>
		result.Sql.Contains("\nWHERE ", StringComparison.Ordinal) ? result.Sql[(result.Sql.IndexOf("\nWHERE ", StringComparison.Ordinal) + 7)..] : string.Empty;

	[Theory]
	[MemberData(nameof(SqlGoldenTests.Dialects), MemberType = typeof(SqlGoldenTests))]
	public void CSharp_NullableEnumNames_MatchCSharp(string dialect)
	{
		string r = Q(dialect, "Review");
		string f = Q(dialect, "Phase");
		string p0 = (dialect == "Oracle" ? ":" : "@") + "p0";

		SqlQueryResult empty = Build(dialect, NullSemantics.CSharp, o => o.Review.ToString() == "");
		SqlQueryResult notEmpty = Build(dialect, NullSemantics.CSharp, o => o.Review.ToString() != "");
		SqlQueryResult equal = Build(dialect, NullSemantics.CSharp, o => o.Review.ToString() == "Active");
		SqlQueryResult notEqual = Build(dialect, NullSemantics.CSharp, o => o.Review.ToString() != "Active");
		SqlQueryResult textNotEqual = Build(dialect, NullSemantics.CSharp, o => o.Phase.ToString() != "Active");
		SqlQueryResult invalid = Build(dialect, NullSemantics.CSharp, o => o.Review.ToString() != "Nope");

		Assert.Equal($"({r} IS NULL)", Where(empty));
		Assert.Empty(empty.Parameters);
		Assert.Equal($"({r} IS NOT NULL)", Where(notEmpty));
		Assert.Empty(notEmpty.Parameters);
		Assert.Equal($"({r} = {p0})", Where(equal));
		Assert.Equal(GoldenStatus.Active, Assert.Single(equal.Parameters).Value);
		Assert.Equal($"(({r} <> {p0}) OR {r} IS NULL)", Where(notEqual));
		Assert.Equal($"(({f} <> {p0}) OR {f} IS NULL)", Where(textNotEqual));
		Assert.Equal("Active", Assert.Single(textNotEqual.Parameters).Value);
		Assert.Equal(string.Empty, Where(invalid));
	}

	[Theory]
	[MemberData(nameof(SqlGoldenTests.Dialects), MemberType = typeof(SqlGoldenTests))]
	public void Relational_NullableEnumNames_KeepPlainComparisons(string dialect)
	{
		string r = Q(dialect, "Review");
		string p0 = (dialect == "Oracle" ? ":" : "@") + "p0";

		Assert.Equal("(1 = 0)", Where(Build(dialect, NullSemantics.Relational, o => o.Review.ToString() == "")));
		Assert.Equal($"({r} <> {p0})", Where(Build(dialect, NullSemantics.Relational, o => o.Review.ToString() != "Active")));
	}

	public static TheoryData<string, int[]> Predicates => new()
	{
		{ "== \"\"", [3] },
		{ "!= \"\"", [1, 2] },
		{ "== \"Active\"", [1] },
		{ "!= \"Active\"", [2, 3] },
	};

	internal static Expression<Func<ReviewRow, bool>> Predicate(string name) => name switch
	{
		"== \"\"" => r => r.Review.ToString() == "",
		"!= \"\"" => r => r.Review.ToString() != "",
		"== \"Active\"" => r => r.Review.ToString() == "Active",
		_ => r => r.Review.ToString() != "Active",
	};

	internal static ReviewRow[] Rows =>
	[
		new() { Id = 1, Review = GoldenStatus.Active },
		new() { Id = 2, Review = GoldenStatus.Closed },
		new() { Id = 3, Review = null },
	];

	[Theory]
	[MemberData(nameof(Predicates))]
	public async Task Sqlite_CSharpSemantics_MatchesLinqToObjects(string name, int[] expected)
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Reviews (Id INTEGER PRIMARY KEY, Review INTEGER NULL)",
			"INSERT INTO Reviews (Id, Review) VALUES (1, 1), (2, 2), (3, NULL)");
		var builder = new DataSqlBuilder(SqlDialectDefinition.Sqlite, new DataSqlBuilderOptions { NullSemantics = NullSemantics.CSharp });
		Expression<Func<ReviewRow, bool>> predicate = Predicate(name);

		List<int> ids = await db.QueryAsync(
			builder.BuildSelect(DataQuery.For<ReviewRow>().Where(predicate).OrderBy(r => r.Id).Select(r => r.Id)),
			reader => reader.GetInt32(0));

		Assert.Equal(expected, ids);
		Assert.Equal(expected, Rows.Where(predicate.Compile()).Select(r => r.Id));
	}
}
