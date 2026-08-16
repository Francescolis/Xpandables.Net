namespace System.Data.Tests;

/// <summary>
/// Covers the predicate-composition API: filtering on joined entities, OR/NOT combinators, and the
/// <see cref="SqlFunctions"/> predicate markers.
/// </summary>
public sealed class DataSpecificationPredicateTests
{
	[Fact]
	public void OrWhere_Should_Combine_With_Or()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Id == 1)
			.OrWhere(e => e.Id == 2)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" OR ", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain(" AND ", result.Sql, StringComparison.Ordinal);
		Assert.Equal(2, result.Parameters.Count);
	}

	[Fact]
	public void OrWhere_Should_Apply_To_The_Whole_Accumulated_Predicate()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Id == 1)
			.Where(e => e.Rank == 2)
			.OrWhere(e => e.Id == 3)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// (a AND b) OR c, not a AND (b OR c).
		Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
		Assert.Contains(") OR (", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void OrWhere_As_First_Predicate_Should_Stand_Alone()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.OrWhere(e => e.Id == 1)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain(" OR ", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void WhereNot_Should_Negate_The_Predicate()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.WhereNot(e => e.IsDeleted)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("=0", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void WhereNot_Should_Combine_With_And()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Id == 1)
			.WhereNot(e => e.IsDeleted)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_On_Joined_Entity_Should_Reference_The_Join_Alias()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where<JoinedEntity>((e, j) => j.Label == "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("t1.[Label]", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_On_Base_And_Joined_Entity_Should_Combine_Without_Cast_Failure()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where(e => e.Id == 1)
			.Where<JoinedEntity>((e, j) => j.Label == "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// Merging a single-parameter predicate with a two-parameter one used to be an InvalidCastException.
		Assert.Contains("t0.[Id]", result.Sql, StringComparison.Ordinal);
		Assert.Contains("t1.[Label]", result.Sql, StringComparison.Ordinal);
		Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Two_Predicates_On_The_Same_Joined_Type_Should_Share_One_Alias()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where<JoinedEntity>((e, j) => j.Label == "x")
			.Where<JoinedEntity>((e, j) => j.OwnerId > 0)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("t1.[Label]", result.Sql, StringComparison.Ordinal);
		Assert.Contains("t1.[OwnerId]", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void OrWhere_On_Joined_Entity_Should_Combine_With_Or()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where(e => e.Id == 1)
			.OrWhere<JoinedEntity>((e, j) => j.Label == "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(") OR (", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Like_Marker_Should_Emit_Like_With_Parameter()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Like(e.Name, "a%b"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("LIKE @p0", result.Sql, StringComparison.Ordinal);
		// The pattern is passed through verbatim; wildcards are the caller's.
		Assert.Equal("a%b", Assert.Single(result.Parameters).Value);
	}

	[Fact]
	public void Like_Marker_With_Escape_Should_Emit_Escape_Clause()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Like(e.Name, @"100\%", @"\"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(@"ESCAPE '\'", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Like_Marker_With_Multi_Character_Escape_Should_Throw()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Like(e.Name, "a", "ab"))
			.Build();

		_ = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(spec));
	}

	[Fact]
	public void NotLike_Marker_Should_Emit_Not_Like()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.NotLike(e.Name, "a%"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("NOT LIKE", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Between_Marker_Should_Emit_Between_With_Two_Parameters()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Between(e.Rank, 1, 10))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("BETWEEN @p0 AND @p1", result.Sql, StringComparison.Ordinal);
		Assert.Equal(2, result.Parameters.Count);
	}

	[Fact]
	public void In_Marker_Should_Emit_In_List()
	{
		var builder = new MsDataSqlBuilder();
		int[] ids = [1, 2, 3];
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.In(e.Id, ids))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("IN (@p0, @p1, @p2)", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Exists_Marker_Should_Emit_Exists_Subquery()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Exists("SELECT 1 FROM [Other] o WHERE o.OwnerId = t0.[Id]"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("EXISTS (SELECT 1 FROM [Other] o WHERE o.OwnerId = t0.[Id])", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Exists_Marker_With_Empty_Subquery_Should_Throw()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => SqlFunctions.Exists("   "))
			.Build();

		_ = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(spec));
	}

	[Fact]
	public void Where_Should_Reject_Null_Predicate()
	{
		DataSpecificationBuilder<PredicateEntity> builder = DataSpecification.For<PredicateEntity>();

		_ = Assert.Throws<ArgumentNullException>(() => builder.Where(null!));
	}
}

public sealed class JoinedEntity
{
	public int Id { get; set; }

	public int OwnerId { get; set; }

	public string? Label { get; set; }
}
