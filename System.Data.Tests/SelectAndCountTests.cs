using System.Text.RegularExpressions;

namespace System.Data.Tests;

/// <summary>
/// The SELECT and the COUNT of a paged query come from one translation, and the COUNT is the one
/// <see cref="IDataSqlBuilder.BuildCount{TEntity, TResult}(IDataQuery{TEntity, TResult})"/> writes, up to the names
/// of its parameters.
/// </summary>
public sealed partial class SelectAndCountTests
{
	public static IEnumerable<object[]> Cases()
	{
		foreach (string dialect in new[] { "mssql", "postgres", "mysql", "oracle", "sqlite" })
		{
			foreach (string shape in new[] { "plain", "filtered", "paged", "top", "joined", "grouped", "distinct" })
			{
				yield return [dialect, shape];
			}
		}
	}

	[Theory]
	[MemberData(nameof(Cases))]
	public void TheCount_IsWhatBuildCountWrites(string dialect, string shape)
	{
		IDataSqlBuilder builder = Builder(dialect);
		IDataQuery<CountedEntity, CountedEntity> query = Query(shape);

		SqlPagedQueryResult both = builder.BuildSelectAndCount(query);
		SqlQueryResult count = builder.BuildCount(query);

		Assert.Equal(Normalize(count), Normalize(both.Count));
		Assert.Equal(count.Parameters.Select(p => p.Value), both.Count.Parameters.Select(p => p.Value));
	}

	[Theory]
	[MemberData(nameof(Cases))]
	public void TheSelect_IsWhatBuildSelectWrites(string dialect, string shape)
	{
		IDataSqlBuilder builder = Builder(dialect);
		IDataQuery<CountedEntity, CountedEntity> query = Query(shape);

		SqlQueryResult select = builder.BuildSelect(query);
		SqlPagedQueryResult both = builder.BuildSelectAndCount(query);

		Assert.Equal(select.Sql, both.Select.Sql);
		Assert.Equal(select.Parameters.Select(p => (p.Name, p.Value)), both.Select.Parameters.Select(p => (p.Name, p.Value)));
	}

	[Fact]
	public void ACustomBuilder_GetsBothStatementsFromItsOwnMethods()
	{
		IDataSqlBuilder builder = new CountingBuilder();
		IDataQuery<CountedEntity, CountedEntity> query = Query("filtered");

		SqlPagedQueryResult both = builder.BuildSelectAndCount(query);

		Assert.Equal("custom select", both.Select.Sql);
		Assert.Equal("custom count", both.Count.Sql);
	}

	private static IDataSqlBuilder Builder(string dialect) => dialect switch
	{
		"mssql" => new MsDataSqlBuilder(),
		"postgres" => new PostgreDataSqlBuilder(),
		"mysql" => new MyDataSqlBuilder(),
		"oracle" => new OracleDataSqlBuilder(),
		_ => new LiteDataSqlBuilder(),
	};

	private static IDataQuery<CountedEntity, CountedEntity> Query(string shape) => shape switch
	{
		"plain" => DataQuery.For<CountedEntity>().Select(e => e),
		"filtered" => DataQuery.For<CountedEntity>().Where(e => e.Amount > 3 && e.Name != "x").OrderBy(e => e.Id).Select(e => e),
		"paged" => DataQuery.For<CountedEntity>().Where(e => e.Amount > 3).OrderBy(e => e.Name).Page(2, 20).Select(e => e),
		"top" => DataQuery.For<CountedEntity>().Where(e => e.Amount > 3).OrderBy(e => e.Id).Take(5).Select(e => e),
		"joined" => DataQuery.For<CountedEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where<JoinedEntity>((e, j) => j.Label == "y" && e.Amount < 9)
			.OrderBy(e => e.Id)
			.Page(1, 10)
			.Select(e => e),
		"grouped" => DataQuery.For<CountedEntity>().Where(e => e.Amount > 1).GroupBy(e => e.Name).Having(e => e.Amount > 2).Select(e => e),
		_ => DataQuery.For<CountedEntity>().Where(e => e.Amount > 1).Distinct().Take(3).Select(e => e),
	};

	/// <summary>The statement with each parameter named by its position.</summary>
	private static string Normalize(SqlQueryResult result)
	{
		string sql = result.Sql;
		for (int i = 0; i < result.Parameters.Count; i++)
		{
			sql = Regex.Replace(sql, $@"(?<=[@:$]){Regex.Escape(result.Parameters[i].Name)}\b", $"arg{i}");
		}

		return sql;
	}

	public sealed class CountedEntity
	{
		public int Id { get; set; }

		public string? Name { get; set; }

		public decimal Amount { get; set; }
	}

	private sealed class CountingBuilder : IDataSqlBuilder
	{
		public SqlDialect Dialect => SqlDialect.SqlServer;

		public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => new("custom select", []);

		public SqlQueryResult BuildCount<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => new("custom count", []);

		public SqlQueryResult BuildInsert<TEntity>(TEntity entity) where TEntity : class => throw new NotSupportedException();

		public SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data) where TData : class => throw new NotSupportedException();

		public SqlQueryResult BuildInsertBatch<TEntity>(IEnumerable<TEntity> entities) where TEntity : class => throw new NotSupportedException();

		public SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater) where TEntity : class => throw new NotSupportedException();

		public SqlQueryResult BuildDelete<TEntity>(IDataQuery<TEntity, TEntity> query) where TEntity : class => throw new NotSupportedException();

		public string GetTableName<TEntity>() where TEntity : class => throw new NotSupportedException();

		public IReadOnlyDictionary<string, string> GetColumnMappings<TEntity>() where TEntity : class => throw new NotSupportedException();
	}
}
