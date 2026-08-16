namespace System.Data.Tests;

/// <summary>
/// Covers date and time translation, which did not exist before: every component access previously
/// reached the "cannot extract value from member expression" throw.
/// </summary>
public sealed class SqlBuilderDateFunctionTests
{
	[Theory]
	[InlineData(SqlDialect.SqlServer, "DATEPART(YEAR")]
	[InlineData(SqlDialect.PostgreSql, "EXTRACT(YEAR")]
	[InlineData(SqlDialect.MySql, "YEAR(")]
	[InlineData(SqlDialect.Oracle, "EXTRACT(YEAR")]
	[InlineData(SqlDialect.SQLite, "strftime('%Y'")]
	public void Year_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.Year == 2026)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "DATEPART(MONTH")]
	[InlineData(SqlDialect.PostgreSql, "EXTRACT(MONTH")]
	[InlineData(SqlDialect.MySql, "MONTH(")]
	[InlineData(SqlDialect.Oracle, "EXTRACT(MONTH")]
	[InlineData(SqlDialect.SQLite, "strftime('%m'")]
	public void Month_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.Month == 3)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "CAST(")]
	[InlineData(SqlDialect.PostgreSql, "DATE_TRUNC('day'")]
	[InlineData(SqlDialect.MySql, "DATE(")]
	[InlineData(SqlDialect.Oracle, "TRUNC(")]
	[InlineData(SqlDialect.SQLite, "date(")]
	public void Date_Truncation_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.Date == DateTime.UnixEpoch)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "DATEADD(DAY")]
	[InlineData(SqlDialect.PostgreSql, "make_interval(days")]
	[InlineData(SqlDialect.MySql, "DATE_ADD(")]
	[InlineData(SqlDialect.Oracle, "NUMTODSINTERVAL")]
	[InlineData(SqlDialect.SQLite, "datetime(")]
	public void AddDays_Should_Use_Dialect_Function(SqlDialect dialect, string expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.AddDays(7) > DateTime.UnixEpoch)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(expected, result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer, "ADD_MONTHS", false)]
	[InlineData(SqlDialect.Oracle, "ADD_MONTHS", true)]
	public void AddMonths_Should_Use_Oracle_Specific_Function(SqlDialect dialect, string marker, bool expected)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.AddMonths(1) > DateTime.UnixEpoch)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Equal(expected, result.Sql.Contains(marker, StringComparison.Ordinal));
	}

	[Fact]
	public void DayOfWeek_Should_Be_Session_Independent_On_SqlServer()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.DayOfWeek == DayOfWeek.Monday)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// DATEPART(weekday, ...) alone depends on SET DATEFIRST.
		Assert.Contains("@@DATEFIRST", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void DayOfWeek_Should_Be_Territory_Independent_On_Oracle()
	{
		var builder = new OracleDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.DayOfWeek == DayOfWeek.Monday)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// TO_CHAR(x, 'D') would depend on NLS_TERRITORY; 1970-01-04 was a Sunday.
		Assert.Contains("1970-01-04", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("'D'", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void DayOfWeek_Should_Offset_MySql_One_Based_Result()
	{
		var builder = new MyDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.DayOfWeek == DayOfWeek.Monday)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("DAYOFWEEK(", result.Sql, StringComparison.Ordinal);
		Assert.Contains("- 1", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("WEEKDAY(", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Postgres_DatePart_Should_Cast_To_Integer()
	{
		var builder = new PostgreDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.CreatedOn.Year == 2026)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// PostgreSQL 14+ returns numeric from EXTRACT; without the cast the int comparison coerces.
		Assert.Contains("AS integer)", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Nullable_Date_Component_Should_Translate()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.ModifiedOn!.Value.Year == 2026)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("DATEPART(YEAR", result.Sql, StringComparison.Ordinal);
		Assert.Contains("ModifiedOn", result.Sql, StringComparison.Ordinal);
	}
}
