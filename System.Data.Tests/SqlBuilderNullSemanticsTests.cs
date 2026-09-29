namespace System.Data.Tests;

/// <summary>
/// Covers <see cref="NullSemantics.CSharp"/>, which expands comparisons so
/// that <c>NULL</c> behaves as C# does rather than as SQL's three-valued logic does.
/// </summary>
public sealed class SqlBuilderNullSemanticsTests
{
	private static MsDataSqlBuilder CreateBuilder(NullSemantics semantics) =>
		new(new DataSqlBuilderOptions { NullSemantics = semantics });

	[Fact]
	public void Relational_By_Default()
	{
		var options = new DataSqlBuilderOptions();

		Assert.Equal(NullSemantics.Relational, options.NullSemantics);
	}

	[Fact]
	public void Disabled_NotEquals_On_Nullable_Column_Should_Emit_Plain_Comparison()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.Relational);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category != "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.DoesNotContain("IS NULL", result.Sql, StringComparison.Ordinal);
		Assert.Single(result.Parameters);
	}

	[Fact]
	public void Enabled_NotEquals_On_Nullable_Column_Should_Include_Null_Rows()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category != "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("<>", result.Sql, StringComparison.Ordinal);
		Assert.Contains("IS NULL", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Enabled_NotEquals_Should_Not_Duplicate_Parameters()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category != "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// The expansion re-interpolates already-translated fragments. Re-translating instead would
		// silently append a second parameter and shift every subsequent name.
		Assert.Single(result.Parameters);
	}

	[Fact]
	public void Enabled_NotEquals_On_NonNullable_Column_Should_Not_Expand()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Name != "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// Name is [Required], so it can never be NULL and the expansion would be pure overhead.
		Assert.DoesNotContain("IS NULL", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Enabled_Equals_Against_Constant_Should_Not_Expand()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category == "x")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// `col = @p` already excludes NULL, matching C#. Only <> loses rows.
		Assert.DoesNotContain("IS NULL", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Enabled_Equals_Between_Two_Nullable_Columns_Should_Expand()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.ParentId == e.OtherId)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("IS NULL AND", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Enabled_NotEquals_Between_Two_Nullable_Columns_Should_Expand_Three_Ways()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.ParentId != e.OtherId)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("IS NULL AND", result.Sql, StringComparison.Ordinal);
		Assert.Contains("IS NOT NULL AND", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Enabled_Comparison_Against_Null_Literal_Should_Stay_Is_Null()
	{
		MsDataSqlBuilder builder = CreateBuilder(NullSemantics.CSharp);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category == null)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("IS NULL", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("<>", result.Sql, StringComparison.Ordinal);
		Assert.Empty(result.Parameters);
	}
}
