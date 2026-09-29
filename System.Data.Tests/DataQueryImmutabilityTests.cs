namespace System.Data.Tests;

/// <summary><see cref="DataQueryBuilder{TData}"/> is immutable: a base query can be branched (System.Data review D3b).</summary>
public sealed class DataQueryImmutabilityTests
{
	private static readonly LiteDataSqlBuilder Builder = new();

	private static string Sql(DataQueryBuilder<GoldenOrder> builder) => Builder.BuildSelect(builder.Select(o => o.Id)).Sql;

	private static string Where(string sql) => sql[(sql.IndexOf("\nWHERE ", StringComparison.Ordinal) + 7)..];

	[Fact]
	public void Branches_DoNotShareState()
	{
		DataQueryBuilder<GoldenOrder> root = DataQuery.For<GoldenOrder>().Where(o => o.Active);
		DataQueryBuilder<GoldenOrder> a = root.OrderBy(o => o.Id).Take(5);
		DataQueryBuilder<GoldenOrder> b = root.Where(o => o.Quantity > 1);

		DataQuery<GoldenOrder, GoldenOrder> rootQuery = root.Build();
		Assert.Empty(rootQuery.OrderBy);
		Assert.Null(rootQuery.Take);
		Assert.Equal("(t0.\"Active\" = 1)", Where(Sql(root)));

		Assert.Single(a.Build().OrderBy);
		Assert.Contains("WHERE (t0.\"Active\" = 1)\n", Sql(a), StringComparison.Ordinal);

		DataQuery<GoldenOrder, GoldenOrder> bQuery = b.Build();
		Assert.Empty(bQuery.OrderBy);
		Assert.Null(bQuery.Take);
		Assert.Equal("((t0.\"Active\" = 1) AND (t0.\"Quantity\" > @p0))", Where(Sql(b)));
	}

	public static TheoryData<string> Steps => [.. StepsByName.Keys];

	private static readonly Dictionary<string, Func<DataQueryBuilder<GoldenOrder>, DataQueryBuilder<GoldenOrder>>> StepsByName = new()
	{
		["Where"] = q => q.Where(o => o.Quantity > 1),
		["OrWhere"] = q => q.OrWhere(o => o.Quantity > 1),
		["WhereNot"] = q => q.WhereNot(o => o.Quantity > 1),
		["Where1"] = q => q.Where<GoldenCustomer>((o, c) => c.City == "x"),
		["Where2"] = q => q.Where<GoldenCustomer, GoldenLine>((o, c, l) => l.Amount > 1m),
		["OrWhere1"] = q => q.OrWhere<GoldenCustomer>((o, c) => c.City == "x"),
		["WhereNot1"] = q => q.WhereNot<GoldenCustomer>((o, c) => c.City == "x"),
		["InnerJoin"] = q => q.InnerJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "p2"),
		["LeftJoin"] = q => q.LeftJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "p2"),
		["RightJoin"] = q => q.RightJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "p2"),
		["FullJoin"] = q => q.FullJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "p2"),
		["CrossJoin"] = q => q.CrossJoin<GoldenOrder>("p2"),
		["OrderBy"] = q => q.OrderBy(o => o.Name),
		["OrderByDescending"] = q => q.OrderByDescending(o => o.Name),
		["ThenBy"] = q => q.ThenBy(o => o.Name),
		["ThenByDescending"] = q => q.ThenByDescending(o => o.Name),
		["Skip"] = q => q.Skip(3),
		["Take"] = q => q.Take(3),
		["Page"] = q => q.Page(1, 3),
		["Distinct"] = q => q.Distinct(),
		["GroupBy"] = q => q.GroupBy(o => o.Status),
		["Having"] = q => q.Having(o => SqlFunctions.Count() > 1),
	};

	[Theory]
	[MemberData(nameof(Steps))]
	public void EveryBuilderMethod_ReturnsANewInstance(string step)
	{
		DataQueryBuilder<GoldenOrder> root = DataQuery.For<GoldenOrder>()
			.InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id)
			.InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id)
			.Where(o => o.Active);
		string before = Sql(root);

		DataQueryBuilder<GoldenOrder> next = StepsByName[step](root);

		Assert.NotSame(root, next);
		Assert.Equal(before, Sql(root));
	}

	[Fact]
	public void Top_ReturnsANewInstance()
	{
		DataQueryBuilder<GoldenOrder> root = DataQuery.For<GoldenOrder>();
		string before = Sql(root);

		Assert.NotSame(root, root.Top(2));
		Assert.Equal(before, Sql(root));
	}

	[Fact]
	public void Having_Twice_CombinesWithAnd()
	{
		string sql = Builder.BuildSelect(DataQuery.For<GoldenOrder>()
			.GroupBy(o => o.Status)
			.Having(o => SqlFunctions.Count() > 1)
			.Having(o => SqlFunctions.Sum(o.Quantity) > 10)
			.Select(o => o.Status)).Sql;

		Assert.Contains("HAVING ((COUNT(*) > @p0) AND (SUM(t0.\"Quantity\") > @p1))", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void JoinedPredicate_NarrowFirst_Builds()
	{
		DataQueryBuilder<GoldenOrder> joined = DataQuery.For<GoldenOrder>()
			.InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id)
			.InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id);

		string narrowFirst = Sql(joined
			.Where<GoldenLine>((o, l) => l.Amount > 5m)
			.Where<GoldenCustomer, GoldenLine>((o, c, l) => c.City == "x"));
		string wideFirst = Sql(joined
			.Where<GoldenCustomer, GoldenLine>((o, c, l) => c.City == "x")
			.Where<GoldenLine>((o, l) => l.Amount > 5m));

		Assert.Equal("((t2.\"Amount\" > @p0) AND (t1.\"City\" = @p1))", Where(narrowFirst));
		Assert.Equal("((t1.\"City\" = @p0) AND (t2.\"Amount\" > @p1))", Where(wideFirst));
	}

	[Fact]
	public void IncompatiblePredicates_ThrowAtBuild()
	{
		DataQueryBuilder<GoldenOrder> query = DataQuery.For<GoldenOrder>()
			.InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id)
			.InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id)
			.Where<GoldenCustomer>((o, c) => c.City == "x")
			.Where<GoldenLine>((o, l) => l.Amount > 1m);

		Assert.Throws<NotSupportedException>(() => query.Build());
	}

	[Fact]
	public void OrWhere_AppliesToTheAccumulatedPredicate() =>
		Assert.Equal(
			"(((t0.\"Active\" = 1) AND (t0.\"Quantity\" > @p0)) OR (t0.\"Name\" = @p1))",
			Where(Sql(DataQuery.For<GoldenOrder>().Where(o => o.Active).Where(o => o.Quantity > 1).OrWhere(o => o.Name == "x"))));
}
