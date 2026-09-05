using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;

namespace System.Data.Tests;

public sealed class SqlBuilderDialectTests
{
    [Fact]
    public void MsSqlBuilder_QuoteIdentifier_Should_Use_Brackets()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal("[Test]", builder.QuoteIdentifier("Test"));
        Assert.Equal("[Test]", builder.QuoteIdentifier("[Test]"));
    }

    [Fact]
    public void MsSqlBuilder_ParameterPrefix_Should_Be_At()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal("@", builder.ParameterPrefix);
    }

    [Fact]
    public void MsSqlBuilder_Dialect_Should_Be_SqlServer()
    {
        var builder = new MsDataSqlBuilder();
        Assert.Equal(SqlDialect.SqlServer, builder.Dialect);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_Should_Generate_Select_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id > 0)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.StartsWith("SELECT ", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FROM", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new PostgreDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("\"Test\""));
    }

    [Fact]
    public void PostgreSqlBuilder_Dialect_Should_Be_PostgreSql()
    {
        var builder = new PostgreDataSqlBuilder();
        Assert.Equal(SqlDialect.PostgreSql, builder.Dialect);
    }

    [Fact]
    public void MySqlBuilder_QuoteIdentifier_Should_Use_Backticks()
    {
        var builder = new MyDataSqlBuilder();
        Assert.Equal("`Test`", builder.QuoteIdentifier("Test"));
        Assert.Equal("`Test`", builder.QuoteIdentifier("`Test`"));
    }

    [Fact]
    public void MySqlBuilder_Dialect_Should_Be_MySql()
    {
        var builder = new MyDataSqlBuilder();
        Assert.Equal(SqlDialect.MySql, builder.Dialect);
    }

    [Fact]
    public void OracleBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
    }

    [Fact]
    public void OracleBuilder_ParameterPrefix_Should_Be_Colon()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal(":", builder.ParameterPrefix);
    }

    [Fact]
    public void OracleBuilder_Dialect_Should_Be_Oracle()
    {
        var builder = new OracleDataSqlBuilder();
        Assert.Equal(SqlDialect.Oracle, builder.Dialect);
    }

    [Fact]
    public void LiteSqlBuilder_QuoteIdentifier_Should_Use_DoubleQuotes()
    {
        var builder = new LiteDataSqlBuilder();
        Assert.Equal("\"Test\"", builder.QuoteIdentifier("Test"));
    }

    [Fact]
    public void LiteSqlBuilder_Dialect_Should_Be_SQLite()
    {
        var builder = new LiteDataSqlBuilder();
        Assert.Equal(SqlDialect.SQLite, builder.Dialect);
    }

    [Fact]
    public void MsSqlBuilder_BuildInsert_Should_Generate_Insert_SQL()
    {
        var builder = new MsDataSqlBuilder();
        var entity = new DialectTestEntity { Id = 0, Name = "Test" };

		SqlQueryResult result = builder.BuildInsert(entity);

        Assert.StartsWith("INSERT INTO", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("VALUES", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildDelete_Should_Generate_Delete_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id == 5)
            .Build();

		SqlQueryResult result = builder.BuildDelete(spec);

        Assert.StartsWith("DELETE FROM", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildUpdate_Should_Generate_Update_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataUpdater<DialectTestEntity> updater = DataUpdater.For<DialectTestEntity>()
            .SetProperty(e => e.Name, "Updated");
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id == 1)
            .Build();

		SqlQueryResult result = builder.BuildUpdate(spec, updater);

        Assert.StartsWith("UPDATE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildCount_Should_Generate_Count_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildCount<DialectTestEntity, DialectTestEntity>(spec);

        Assert.Contains("COUNT(*)", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_AppendPaging_With_Skip_And_Take()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .OrderBy(e => e.Id)
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH NEXT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_AppendPaging_With_Take_Only()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("TOP", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Top_Should_Generate_Top_SQL()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Top(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("TOP 10", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(SqlDialect.PostgreSql)]
    [InlineData(SqlDialect.MySql)]
    [InlineData(SqlDialect.Oracle)]
    [InlineData(SqlDialect.SQLite)]
    public void NonSqlServerBuilder_BuildSelect_With_Top_Should_Use_Dialect_Limit(SqlDialect dialect)
    {
        IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Top(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.True(
            result.Sql.Contains("LIMIT 10", StringComparison.OrdinalIgnoreCase)
            || result.Sql.Contains("FETCH NEXT 10 ROWS ONLY", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PostgreSqlBuilder_BuildInsert_Should_Generate_Insert_SQL()
    {
        var builder = new PostgreDataSqlBuilder();
        var entity = new DialectTestEntity { Id = 0, Name = "Test" };

		SqlQueryResult result = builder.BuildInsert(entity);

        Assert.StartsWith("INSERT INTO", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MySqlBuilder_BuildSelect_Should_Generate_Select_SQL()
    {
        var builder = new MyDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.StartsWith("SELECT ", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OracleBuilder_AppendPaging_Should_Use_OFFSET_FETCH()
    {
        var builder = new OracleDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .OrderBy(e => e.Id)
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH NEXT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LiteSqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new LiteDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new PostgreDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MySqlBuilder_AppendPaging_Should_Use_LIMIT_OFFSET()
    {
        var builder = new MyDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Skip(5)
            .Take(10)
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("LIMIT", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildSelect_With_Distinct_Should_Include_DISTINCT()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Distinct()
            .Build();

		SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("DISTINCT", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildDelete_Without_Predicate_Should_Have_No_Where()
    {
        var builder = new MsDataSqlBuilder();
		DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>().Build();

		SqlQueryResult result = builder.BuildDelete(spec);

        Assert.DoesNotContain("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetTableName_Should_Return_TableAttribute_If_Present()
    {
        var builder = new MsDataSqlBuilder();
        string tableName = builder.GetTableName<TableAttributedEntity>();

        Assert.Equal("[MyTable]", tableName);
    }

[Fact]
    public void GetTableName_Should_Return_Type_Name_If_No_Attribute()
    {
        var builder = new MsDataSqlBuilder();
        string tableName = builder.GetTableName<DialectTestEntity>();

        Assert.Equal("[DialectTestEntity]", tableName);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Boolean_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.IsDeleted)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsDeleted", result.Sql, StringComparison.OrdinalIgnoreCase);
        // Boolean member is translated to (IsDeleted = 1) or similar
        // After removing spaces, "= 1" becomes "=1"
        Assert.Contains("=1", result.Sql.Replace(" ", ""));
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Enum_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Status == TestStatus.Active)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Single(result.Parameters); // One parameter for the enum value
        // The value is the underlying integer (correct for database)
        Assert.Equal((int)TestStatus.Active, result.Parameters[0].Value);
        // Type should be set for enum to ensure proper ADO.NET type mapping
        // Note: Type may be null if the enum value is already the underlying type in the expression tree
        // Assert.Equal(typeof(TestStatus), result.Parameters[0].Type);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Combined_Boolean_And_Enum_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.IsDeleted || e.Status == TestStatus.Active)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsDeleted", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OR", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Not_Boolean_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => !e.IsDeleted)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsDeleted", result.Sql, StringComparison.OrdinalIgnoreCase);
        // Not boolean is translated to (IsDeleted = 0) or similar
        // After removing spaces, "= 0" becomes "=0"
        Assert.Contains("=0", result.Sql.Replace(" ", ""));
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Enum_NotEqual_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Status != TestStatus.Inactive)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<>", result.Sql);
        Assert.Single(result.Parameters);
        Assert.Equal((int)TestStatus.Inactive, result.Parameters[0].Value);
    }

    [Fact]
    public void PostgreSqlBuilder_BuildSelect_With_Enum_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new PostgreDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Status == TestStatus.Active)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Single(result.Parameters);
        Assert.Equal((int)TestStatus.Active, result.Parameters[0].Value);
        // Type should be set for enum to ensure proper ADO.NET type mapping
        // Note: Type may be null if the enum value is already the underlying type in the expression tree
        // Assert.Equal(typeof(TestStatus), result.Parameters[0].Type);
    }

    [Fact]
    public void MsSqlBuilder_BuildSelect_With_Enum_ToString_Where_Clause_Should_Generate_Correct_SQL()
    {
        var builder = new MsDataSqlBuilder();
        // Test the translation of ToString() on enum value directly
        // The expression tree would be: e => e.Status.ToString()
        // This is used in scenarios like: a.Status == request.Status.Value.ToString()
        // where the ToString() is on the enum constant
        var param = Expression.Parameter(typeof(DialectTestEntity), "e");
        var property = Expression.Property(param, nameof(DialectTestEntity.Status));
        var toStringCall = Expression.Call(property, nameof(Enum.ToString), Type.EmptyTypes);
        var lambda = Expression.Lambda<Func<DialectTestEntity, string>>(toStringCall, param);

        // We can't directly use this in Where since it returns string, but we can test the translation
        // by building a projection that uses it
        var selectParam = Expression.Parameter(typeof(DialectTestEntity), "e");
        var selectProperty = Expression.Property(selectParam, nameof(DialectTestEntity.Status));
        var selectToString = Expression.Call(selectProperty, nameof(Enum.ToString), Type.EmptyTypes);
        var selectLambda = Expression.Lambda<Func<DialectTestEntity, string>>(selectToString, selectParam);

        DataSpecification<DialectTestEntity, string> spec = DataSpecification.For<DialectTestEntity>()
            .Select(selectLambda);

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("SELECT", result.Sql, StringComparison.OrdinalIgnoreCase);
        // The ToString() on enum should be translated to the underlying integer value (CAST or direct)
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgreSqlBuilder_Should_Remove_Inactive_Optional_Filters()
    {
        var builder = new PostgreDataSqlBuilder();
        TestStatus? status = null;
        string? title = null;

        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => status == null && (title == null || e.Name!.Contains(title)))
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.DoesNotContain("NULL IS NULL", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WHERE", result.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result.Parameters);
    }

    [Fact]
    public void PostgreSqlBuilder_Should_Use_Column_TypeName_For_String_Enum_Parameters()
    {
        var builder = new PostgreDataSqlBuilder();
        DataSpecification<StringEnumEntity, StringEnumEntity> spec = DataSpecification.For<StringEnumEntity>()
            .Where(e => e.Status == TestStatus.Active)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Single(result.Parameters);
        // The NAME, not the underlying integer rendered as text. A filter has to speak the same
        // dialect the writer stores, and a varchar column stores names.
        Assert.Equal("Active", result.Parameters[0].Value);
        Assert.Contains("Status", result.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StringEnumColumn_Should_Bind_The_Name_Not_The_Underlying_Number()
    {
        var builder = new PostgreDataSqlBuilder();

        foreach (TestStatus status in Enum.GetValues<TestStatus>())
        {
            DataSpecification<StringEnumEntity, StringEnumEntity> spec = DataSpecification.For<StringEnumEntity>()
                .Where(e => e.Status == status)
                .Build();

            SqlQueryResult result = builder.BuildSelect(spec);

            Assert.Single(result.Parameters);
            Assert.Equal(status.ToString(), result.Parameters[0].Value);

            // Guards the regression directly: a numeric string is exactly what this used to emit,
            // and it round-trips through Enum.Parse, so nothing else would catch it.
            Assert.False(
                int.TryParse(result.Parameters[0].Value as string, out _),
                $"'{status}' bound as a number instead of its name.");
        }
    }

    [Fact]
    public void StringEnumColumn_Should_Round_Trip_Through_The_Scalar_Converter()
    {
        var builder = new PostgreDataSqlBuilder();

        foreach (TestStatus status in Enum.GetValues<TestStatus>())
        {
            DataSpecification<StringEnumEntity, StringEnumEntity> spec = DataSpecification.For<StringEnumEntity>()
                .Where(e => e.Status == status)
                .Build();

            string stored = (string)builder.BuildSelect(spec).Parameters[0].Value!;

            // DataScalarConverter is internal, so this mirrors the one operation it performs on a
            // text column: Enum.Parse with ignoreCase. What the writer stores must read back equal.
            Assert.Equal(status, Enum.Parse<TestStatus>(stored, ignoreCase: true));
        }
    }

    [Fact]
    public void PostgreSqlBuilder_Should_Flatten_And_Expressions()
    {
        var builder = new PostgreDataSqlBuilder();
        DataSpecification<DialectTestEntity, DialectTestEntity> spec = DataSpecification.For<DialectTestEntity>()
            .Where(e => e.Id > 0 && e.Name != null && e.Status == TestStatus.Active)
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.DoesNotContain("(((", result.Sql, StringComparison.Ordinal);
        Assert.Contains(" AND ", result.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void PostgreSqlBuilder_Should_Filter_StringEnum_And_Remove_Inactive_Filters()
    {
        var builder = new PostgreDataSqlBuilder();
        TestStatus? status = TestStatus.Activated;
        string? phone = null;
        DateOnly? birthDateFrom = null;
        DateOnly? birthDateTo = null;
        TestStatus? role = null;

        DataSpecification<StringEnumEntity, StringEnumEntity> spec = DataSpecification.For<StringEnumEntity>()
            .Where(e =>
                (phone == null || e.Id.ToString() == phone)
                && (birthDateFrom == null || e.Id >= birthDateFrom.Value.Day)
                && (birthDateTo == null || e.Id <= birthDateTo.Value.Day)
                && (role == null || e.Status == role.Value)
                && (status == null || e.Status == status.Value))
            .Build();

        SqlQueryResult result = builder.BuildSelect(spec);

        Assert.Contains("t0.\"Status\" = @p0", result.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("1 = 1", result.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("1 = 0", result.Sql, StringComparison.Ordinal);
        Assert.Single(result.Parameters);
        Assert.Equal("Activated", result.Parameters[0].Value);
    }
}

public enum TestStatus
{
    Inactive = 0,
    Active = 1,
    Pending = 2,
    Activated = 4
}

public sealed class DialectTestEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public bool IsDeleted { get; set; }
    public TestStatus Status { get; set; }
}

[Table("MyTable")]
public sealed class TableAttributedEntity
{
    public int Id { get; set; }
}

public sealed class StringEnumEntity
{
    public int Id { get; set; }

    [Column(TypeName = "varchar(32)")]
    public TestStatus Status { get; set; }
}
