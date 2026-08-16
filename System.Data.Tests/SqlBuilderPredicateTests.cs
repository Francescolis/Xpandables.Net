using System.ComponentModel.DataAnnotations;

namespace System.Data.Tests;

/// <summary>
/// Covers the WHERE-clause shapes the translator must accept beyond simple comparisons: boolean
/// coercion in every position, nullable booleans, non-short-circuit and bitwise operators, and unary
/// negation.
/// </summary>
public sealed class SqlBuilderPredicateTests
{
	public static TheoryData<SqlDialect> AllDialects =>
	[
		SqlDialect.SqlServer,
		SqlDialect.PostgreSql,
		SqlDialect.MySql,
		SqlDialect.Oracle,
		SqlDialect.SQLite
	];

	[Theory]
	[MemberData(nameof(AllDialects))]
	public void Where_With_Negated_Bool_Or_Bool_Should_Translate_On_Every_Dialect(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => !e.IsDeleted || e.IsValid)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("IsDeleted", result.Sql, StringComparison.Ordinal);
		Assert.Contains("IsValid", result.Sql, StringComparison.Ordinal);
		Assert.Contains(" OR ", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("NOT ", result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[MemberData(nameof(AllDialects))]
	public void Where_With_NonShortCircuit_And_Should_Translate_To_Sql_And(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted & e.IsValid)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("&", result.Sql, StringComparison.Ordinal);
	}

	[Theory]
	[MemberData(nameof(AllDialects))]
	public void Where_With_NonShortCircuit_Or_Should_Translate_To_Sql_Or(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted | e.IsValid)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" OR ", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("|", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Boolean_ExclusiveOr_Should_Expand_To_Or_And_Not_And()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted ^ e.IsValid)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" OR ", result.Sql, StringComparison.Ordinal);
		Assert.Contains("AND NOT", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("^", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Nullable_Bool_Value_Should_Compare_Against_True_Literal()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsArchived!.Value)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("=1", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
		Assert.DoesNotContain("NOT", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Negated_Nullable_Bool_Should_Compare_Against_False_Literal()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => !e.IsArchived!.Value)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("=0", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
		Assert.DoesNotContain("NOT", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Nullable_Bool_GetValueOrDefault_Should_Compare_Against_True_Literal()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsArchived.GetValueOrDefault())
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("=1", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Bool_Equals_True_Should_Emit_Literal_Not_Parameter()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted == true)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Empty(result.Parameters);
		Assert.Contains("=1", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Bool_NotEquals_True_Should_Compare_Against_False_Literal()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted != true)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Empty(result.Parameters);
		Assert.Contains("=0", result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Bool_Equals_True_Should_Use_Postgres_Boolean_Literal()
	{
		var builder = new PostgreDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => e.IsDeleted == true)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("= TRUE", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Flags_Enum_Bitwise_And_Should_Emit_Bitwise_Operator()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => (e.Permissions & TestPermissions.Read) == TestPermissions.Read)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("&", result.Sql, StringComparison.Ordinal);
		Assert.Contains("Permissions", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Integer_ExclusiveOr_Should_Use_Dialect_Operator()
	{
		var sqlServer = new MsDataSqlBuilder();
		var postgres = new PostgreDataSqlBuilder();
		var oracle = new OracleDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => (e.Rank ^ 3) == 1)
			.Build();

		Assert.Contains("^", sqlServer.BuildSelect(spec).Sql, StringComparison.Ordinal);
		Assert.Contains("#", postgres.BuildSelect(spec).Sql, StringComparison.Ordinal);
		Assert.Contains("BITXOR", oracle.BuildSelect(spec).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Negated_Composite_Should_Coerce_Operands_To_Conditions()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => !(e.IsDeleted && e.IsValid))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("NOT", result.Sql, StringComparison.Ordinal);
		// Both members must be compared, never emitted as bare columns inside NOT (...).
		Assert.Equal(2, CountOccurrences(result.Sql.Replace(" ", string.Empty, StringComparison.Ordinal), "=1"));
	}

	[Fact]
	public void Where_With_Negated_Amount_Should_Emit_Unary_Minus()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => -e.Rank > 5)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("(-", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_With_Math_Abs_Should_Translate_To_Abs_Function()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => Math.Abs(e.Rank) > 5)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("ABS(", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Where_Called_Twice_Should_Combine_With_And()
	{
		var builder = new MsDataSqlBuilder();
		DataSpecification<PredicateEntity, PredicateEntity> spec = DataSpecification.For<PredicateEntity>()
			.Where(e => !e.IsDeleted)
			.Where(e => e.IsValid)
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
	}

	private static int CountOccurrences(string source, string value)
	{
		int count = 0;
		int index = source.IndexOf(value, StringComparison.Ordinal);

		while (index >= 0)
		{
			count++;
			index = source.IndexOf(value, index + value.Length, StringComparison.Ordinal);
		}

		return count;
	}
}

[Flags]
public enum TestPermissions
{
	None = 0,
	Read = 1,
	Write = 2,
	Delete = 4
}

public sealed class PredicateEntity
{
	public int Id { get; set; }

	public int Rank { get; set; }

	[Required]
	public string Name { get; set; } = string.Empty;

	public string? Category { get; set; }

	public bool IsDeleted { get; set; }

	public bool IsValid { get; set; }

	public bool? IsArchived { get; set; }

	public int? ParentId { get; set; }

	public int? OtherId { get; set; }

	public TestPermissions Permissions { get; set; }

	public DateTime CreatedOn { get; set; }

	public DateTime? ModifiedOn { get; set; }
}
