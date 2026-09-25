namespace System.Data.Tests;

/// <summary>
/// On PostgreSQL a set is one array parameter whatever its size, so a compiled query can take the set as an
/// argument.
/// </summary>
public sealed class PostgreSqlArrayTests
{
	private static readonly CompiledDataQuery<ArrayRow, int[], ArrayRow> ByIds =
		DataQuery.Compile<ArrayRow, int[], ArrayRow>(args => DataQuery.For<ArrayRow>().Where(r => args.Value.Contains(r.Id)).Build());

	[Theory]
	[InlineData(1)]
	[InlineData(3)]
	[InlineData(500)]
	public void ASet_IsOneArrayParameter_WhateverItsSize(int size)
	{
		int[] ids = [.. Enumerable.Range(1, size)];

		SqlQueryResult result = new PostgreDataSqlBuilder().BuildSelect(
			DataQuery.For<ArrayRow>().Where(r => ids.Contains(r.Id)).Build());

		Assert.Contains("= ANY(@p0)", result.Sql, StringComparison.Ordinal);
		SqlParameter parameter = Assert.Single(result.Parameters);
		Assert.Equal(SqlParameterKind.Array, parameter.Kind);
		Assert.Equal(size, parameter.Values!.Count);
	}

	[Fact]
	public void TheSqlOfASet_DoesNotDependOnItsSize()
	{
		var builder = new PostgreDataSqlBuilder();
		int[] two = [1, 2];
		int[] five = [1, 2, 3, 4, 5];

		string first = builder.BuildSelect(DataQuery.For<ArrayRow>().Where(r => two.Contains(r.Id)).Build()).Sql;
		string second = builder.BuildSelect(DataQuery.For<ArrayRow>().Where(r => five.Contains(r.Id)).Build()).Sql;

		Assert.Equal(first, second);
	}

	[Fact]
	public void ACompiledQuery_TakesTheSetAsAnArgument()
	{
		var builder = new PostgreDataSqlBuilder();

		SqlQueryResult first = ByIds.Bind([4, 5]).BuildSelect(builder);
		SqlQueryResult second = ByIds.Bind([7]).BuildSelect(builder);

		Assert.Equal(first.Sql, second.Sql);
		Assert.Equal([4, 5], Assert.Single(first.Parameters).Values!.Cast<int>());
		Assert.Equal([7], Assert.Single(second.Parameters).Values!.Cast<int>());
		Assert.False(Assert.Single(first.Parameters).IsArgument);
	}

	[Theory]
	[InlineData("mssql")]
	[InlineData("mysql")]
	[InlineData("oracle")]
	[InlineData("sqlite")]
	public void ACompiledSetArgument_IsRefusedWhereASetIsAnInList(string dialect)
	{
		IDataSqlBuilder builder = dialect switch
		{
			"mssql" => new MsDataSqlBuilder(),
			"mysql" => new MyDataSqlBuilder(),
			"oracle" => new OracleDataSqlBuilder(),
			_ => new LiteDataSqlBuilder(),
		};

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => ByIds.Bind([1]).BuildSelect(builder));
		Assert.Contains("PostgreSQL", exception.Message, StringComparison.Ordinal);
	}

	public sealed class ArrayRow
	{
		public int Id { get; set; }
	}
}
