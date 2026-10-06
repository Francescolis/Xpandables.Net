namespace System.Data.Tests;

/// <summary>
/// Covers set-membership translation: inline IN below the threshold, OR-ed batches above it, and the
/// table-valued / array parameter paths.
/// </summary>
public sealed class SqlBuilderInCollectionTests
{
	private static DataQuery<PredicateEntity, PredicateEntity> SpecFor(IReadOnlyCollection<int> ids) =>
		DataQuery.For<PredicateEntity>()
			.Where(e => ids.Contains(e.Id))
			.Build();

	private static int[] Ids(int count) => [.. Enumerable.Range(1, count)];

	[Fact]
	public void Below_Threshold_Should_Emit_Single_Inline_In_List()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(5)));

		Assert.Contains("IN (", result.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain(" OR ", result.Sql, StringComparison.Ordinal);
		Assert.Equal(5, result.Parameters.Count);
		Assert.All(result.Parameters, p => Assert.Equal(SqlParameterKind.Scalar, p.Kind));
	}

	[Fact]
	public void ArrayElement_NumericConversion_BindsTheConvertedValue()
	{
		byte first = 1;
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => new int[] { first, 2 }.Contains(e.Id))
			.Build();

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(spec);

		Assert.Equal(2, result.Parameters.Count);
		Assert.All(result.Parameters, p => Assert.IsType<int>(p.Value));
	}

	[Fact]
	public void CollectionOfColumns_IsNotSupported()
	{
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => new int[] { e.Rank, 2 }.Contains(e.Id))
			.Build();

		Assert.Throws<NotSupportedException>(() => new MsDataSqlBuilder().BuildSelect(spec));
	}

	[Fact]
	public void Empty_Collection_Should_Emit_False_Predicate()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(SpecFor([]));

		Assert.Empty(result.Parameters);
		Assert.DoesNotContain("IN (", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Above_Batch_Size_Should_Split_Into_Or_Ed_In_Lists()
	{
		var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions
		{
			UseCollectionParameters = false,
			InClauseBatchSize = 10
		});

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(25)));

		Assert.Equal(25, result.Parameters.Count);
		Assert.Equal(3, CountOccurrences(result.Sql, "IN ("));
		Assert.Contains(") OR (", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Oracle_Should_Cap_In_List_At_Its_Hard_Limit()
	{
		var builder = new OracleDataSqlBuilder();

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(2500)));

		// ORA-01795 caps an IN list at 1000 expressions, so 2500 values need three lists.
		Assert.Equal(3, CountOccurrences(result.Sql, "IN ("));
		Assert.Equal(2500, result.Parameters.Count);
	}

	[Fact]
	public void Configured_Batch_Size_Should_Not_Raise_A_Hard_Dialect_Limit()
	{
		var builder = new OracleDataSqlBuilder(new DataSqlBuilderOptions { InClauseBatchSize = 5000 });

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(2500)));

		Assert.Equal(3, CountOccurrences(result.Sql, "IN ("));
	}

	[Fact]
	public void SqlServer_Above_Threshold_Without_Registered_Table_Type_Should_Fall_Back_To_Chunking()
	{
		var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions { CollectionParameterThreshold = 10 });

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(50)));

		// A table-valued parameter needs a pre-existing user-defined table type; without one the only
		// honest option is an inline list.
		Assert.Contains("IN (", result.Sql, StringComparison.Ordinal);
		Assert.All(result.Parameters, p => Assert.Equal(SqlParameterKind.Scalar, p.Kind));
	}

	[Fact]
	public void SqlServer_Above_Threshold_With_Registered_Table_Type_Should_Bind_Tvp()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 10, ConfigureTableValuedParameter = static (_, _) => { } };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		var builder = new MsDataSqlBuilder(options);

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(50)));

		Assert.Contains("IN (SELECT * FROM @p0)", result.Sql, StringComparison.Ordinal);
		SqlParameter parameter = Assert.Single(result.Parameters);
		Assert.Equal(SqlParameterKind.TableValued, parameter.Kind);
		Assert.Equal("dbo.IntList", parameter.TypeName);
		Assert.Equal(50, parameter.Values?.Count);
	}

	[Fact]
	public void SqlServer_Below_Threshold_Should_Ignore_Registered_Table_Type()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 100 };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		var builder = new MsDataSqlBuilder(options);

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(5)));

		Assert.Equal(5, result.Parameters.Count);
		Assert.DoesNotContain("SELECT * FROM", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Postgres_Above_Threshold_Should_Bind_Array_Without_Any_Ddl()
	{
		var builder = new PostgreDataSqlBuilder(new DataSqlBuilderOptions { CollectionParameterThreshold = 10 });

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(50)));

		Assert.Contains("= ANY(@p0)", result.Sql, StringComparison.Ordinal);
		SqlParameter parameter = Assert.Single(result.Parameters);
		Assert.Equal(SqlParameterKind.Array, parameter.Kind);
		Assert.Equal(typeof(int), parameter.ElementType);
	}

	[Fact]
	public void UseCollectionParameters_False_Should_Disable_The_Tvp_Path()
	{
		var options = new DataSqlBuilderOptions
		{
			CollectionParameterThreshold = 10,
			UseCollectionParameters = false
		};
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		var builder = new MsDataSqlBuilder(options);

		SqlQueryResult result = builder.BuildSelect(SpecFor(Ids(50)));

		Assert.Equal(50, result.Parameters.Count);
		Assert.DoesNotContain("SELECT * FROM", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void InTable_WithoutABinder_ThrowsWhenBuilt()
	{
		var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions());
		int[] ids = Ids(3);

		NotSupportedException error = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InTable(e.Id, ids, "dbo.IntList"))
			.Build()));

		Assert.Contains(nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter), error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void InTable_Should_Bind_Tvp_Regardless_Of_Threshold()
	{
		var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions { ConfigureTableValuedParameter = static (_, _) => { } });
		int[] ids = Ids(3);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InTable(e.Id, ids, "dbo.IntList"))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		SqlParameter parameter = Assert.Single(result.Parameters);
		Assert.Equal(SqlParameterKind.TableValued, parameter.Kind);
		Assert.Equal("dbo.IntList", parameter.TypeName);
	}

	[Theory]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.Oracle)]
	[InlineData(SqlDialect.SQLite)]
	public void InTable_Should_Throw_On_Dialects_Without_Table_Valued_Parameters(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		int[] ids = Ids(3);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InTable(e.Id, ids, "dbo.IntList"))
			.Build();

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(spec));

		Assert.Contains(dialect.ToString(), exception.Message, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.Oracle)]
	[InlineData(SqlDialect.SQLite)]
	public void InArray_Should_Throw_On_Dialects_Without_Array_Parameters(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		int[] ids = Ids(3);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InArray(e.Id, ids))
			.Build();

		_ = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(spec));
	}

	[Fact]
	public void InArray_Should_Bind_Array_On_Postgres()
	{
		var builder = new PostgreDataSqlBuilder();
		int[] ids = Ids(3);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InArray(e.Id, ids))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		Assert.Contains("= ANY(@p0)", result.Sql, StringComparison.Ordinal);
		Assert.Equal(SqlParameterKind.Array, Assert.Single(result.Parameters).Kind);
	}

	[Fact]
	public void InArray_Should_Throw_On_SqlServer()
	{
		var builder = new MsDataSqlBuilder();
		int[] ids = Ids(3);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => SqlFunctions.InArray(e.Id, ids))
			.Build();

		_ = Assert.Throws<NotSupportedException>(() => builder.BuildSelect(spec));
	}

	[Fact]
	public void Negated_Batched_Contains_Should_Wrap_The_Whole_Disjunction()
	{
		var builder = new MsDataSqlBuilder(new DataSqlBuilderOptions
		{
			UseCollectionParameters = false,
			InClauseBatchSize = 10
		});
		int[] ids = Ids(25);
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => !ids.Contains(e.Id))
			.Build();

		SqlQueryResult result = builder.BuildSelect(spec);

		// NOT (A OR B OR C) is De Morgan-equivalent to the intended (NOT A) AND (NOT B) AND (NOT C).
		Assert.Contains("NOT ((", result.Sql, StringComparison.Ordinal);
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
