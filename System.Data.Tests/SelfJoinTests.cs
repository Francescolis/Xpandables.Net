namespace System.Data.Tests;

/// <summary>
/// A table joined to itself. Both sides of the <c>ON</c> predicate were resolved by type, so they were
/// bound to the same table and <c>ON p.Key = e.Key</c> was generated as <c>ON t0.Key = t0.Key</c>; a
/// predicate over the joined side was rejected as ambiguous.
/// </summary>
public sealed class SelfJoinTests
{
	[Fact]
	public void The_On_Predicate_Should_Bind_Each_Side_To_Its_Own_Table()
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(SqlDialect.PostgreSql);
		DataQuery<QueueItem, Guid> query = DataQuery
			.For<QueueItem>()
			.LeftJoin<QueueItem>((e, p) => p.Key == e.Key && p.Sequence < e.Sequence, "p")
			.Select(e => e.Id);

		string sql = builder.BuildSelect(query).Sql;

		Assert.Contains("LEFT JOIN \"QueueItem\" p ON ((p.\"Key\" = t0.\"Key\") AND (p.\"Sequence\" < t0.\"Sequence\"))", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void A_Predicate_Over_The_Joined_Side_Should_Bind_To_The_Joined_Table()
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(SqlDialect.PostgreSql);
		DataQuery<QueueItem, Guid> query = DataQuery
			.For<QueueItem>()
			.LeftJoin<QueueItem>((e, p) => p.Key == e.Key && p.Sequence < e.Sequence, "p")
			.Where(e => e.Sequence > 10)
			.Where<QueueItem>((e, p) => p.Key == null)
			.Select(e => e.Id);

		string sql = builder.BuildSelect(query).Sql;

		Assert.Contains("t0.\"Sequence\" > ", sql, StringComparison.Ordinal);
		Assert.Contains("p.\"Key\" IS NULL", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Joining_Another_Type_Should_Be_Unchanged()
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(SqlDialect.PostgreSql);
		DataQuery<TestEntity, TestEntity> query = DataQuery
			.For<TestEntity>()
			.InnerJoin<RelatedEntity>((e, r) => e.Id == r.ParentId)
			.Where<RelatedEntity>((e, r) => r.Name == "x")
			.Build();

		string sql = builder.BuildSelect(query).Sql;

		Assert.Contains("INNER JOIN \"RelatedEntity\" t1 ON (t0.\"Id\" = t1.\"ParentId\")", sql, StringComparison.Ordinal);
		Assert.Contains("t1.\"Name\" = ", sql, StringComparison.Ordinal);
	}
}

internal sealed class QueueItem
{
	public Guid Id { get; set; }
	public string? Key { get; set; }
	public long Sequence { get; set; }
}
