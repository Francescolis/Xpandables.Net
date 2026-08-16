namespace System.Data.Tests;

/// <summary>
/// Guards against T-SQL string functions leaking into the other dialects. The base class used to
/// hard-code LEN, SUBSTRING, CHARINDEX and LTRIM(RTRIM(...)) for every builder.
/// </summary>
public sealed class SqlBuilderStringFunctionTests
{
	[Theory]
	[InlineData(SqlDialect.SqlServer, "LEN(")]
	[InlineData(SqlDialect.PostgreSql, "LENGTH(")]
	[InlineData(SqlDialect.MySql, "CHAR_LENGTH(")]
	[InlineData(SqlDialect.Oracle, "LENGTH(")]
	[InlineData(SqlDialect.SQLite, "LENGTH(")]
	public void Length_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.Length > 3)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.PostgreSql)]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.Oracle)]
	[InlineData(SqlDialect.SQLite)]
	public void Length_Should_Not_Leak_TSql_Len_To_Other_Dialects(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.Length > 3)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.DoesNotContain("LEN(", result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "CHARINDEX(")]
	[InlineData(SqlDialect.PostgreSql, "STRPOS(")]
	[InlineData(SqlDialect.MySql, "LOCATE(")]
	[InlineData(SqlDialect.Oracle, "INSTR(")]
	[InlineData(SqlDialect.SQLite, "INSTR(")]
	public void IndexOf_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.IndexOf("a", StringComparison.Ordinal) > 0)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void IndexOf_Should_Pass_Haystack_And_Needle_In_Dialect_Order()
	{
		var sqlServer = new MsDataSqlBuilder();
		var postgres = new PostgreDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.IndexOf("a", StringComparison.Ordinal) > 0)
			.Build();

		// CHARINDEX takes (needle, haystack); STRPOS takes (haystack, needle).
		Assert.Contains("CHARINDEX(@p0, ", sqlServer.BuildSelect(spec).Sql, StringComparison.Ordinal);
		Assert.Contains(", @p0)", postgres.BuildSelect(spec).Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "SUBSTRING(")]
	[InlineData(SqlDialect.PostgreSql, "SUBSTRING(")]
	[InlineData(SqlDialect.MySql, "SUBSTRING(")]
	[InlineData(SqlDialect.Oracle, "SUBSTR(")]
	[InlineData(SqlDialect.SQLite, "SUBSTR(")]
	public void Substring_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.Substring(1, 2) == "ab")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Substring_Should_Use_Postgres_From_For_Syntax()
	{
		var builder = new PostgreDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.Substring(1, 2) == "ab")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" FROM ", result.Sql, StringComparison.Ordinal);
		Assert.Contains(" FOR ", result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "LTRIM(RTRIM(")]
	[InlineData(SqlDialect.PostgreSql, "BTRIM(")]
	[InlineData(SqlDialect.MySql, "TRIM(")]
	[InlineData(SqlDialect.Oracle, "TRIM(")]
	[InlineData(SqlDialect.SQLite, "TRIM(")]
	public void Trim_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.Name.Trim() == "a")
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "LTRIM(RTRIM(")]
	[InlineData(SqlDialect.PostgreSql, "BTRIM(")]
	[InlineData(SqlDialect.Oracle, "TRIM(")]
	[InlineData(SqlDialect.SQLite, "TRIM(")]
	public void IsNullOrWhiteSpace_Should_Follow_Dialect_Trim(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => string.IsNullOrWhiteSpace(e.Category))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("IS NULL OR", result.Sql, StringComparison.Ordinal);
		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}
}
