using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace System.Data.Tests;

/// <summary>One translator, <see cref="DataSqlBuilder"/>, over the dialect definitions (System.Data review D3b).</summary>
public sealed class DataSqlBuilderArchitectureTests
{
	[Fact]
	public void DataSqlBuilder_HasNoOverridableOrProtectedMember()
	{
		const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		foreach (MethodInfo method in typeof(DataSqlBuilder).GetMethods(All))
		{
			Assert.False(method.IsVirtual && !method.IsFinal, method.Name);
			Assert.False(method.IsAbstract, method.Name);
			Assert.False(method.IsFamily || method.IsFamilyOrAssembly || method.IsFamilyAndAssembly, method.Name);
		}

		foreach (ConstructorInfo constructor in typeof(DataSqlBuilder).GetConstructors(All))
		{
			Assert.False(constructor.IsFamily || constructor.IsFamilyOrAssembly || constructor.IsFamilyAndAssembly, constructor.ToString());
		}
	}

	[Fact]
	public void NamedBuilders_UseTheSharedDefinitions()
	{
		Assert.Same(SqlDialectDefinition.SqlServer, new MsDataSqlBuilder().Definition);
		Assert.Same(SqlDialectDefinition.PostgreSql, new PostgreDataSqlBuilder().Definition);
		Assert.Same(SqlDialectDefinition.MySql, new MyDataSqlBuilder().Definition);
		Assert.Same(SqlDialectDefinition.Oracle, new OracleDataSqlBuilder().Definition);
		Assert.Same(SqlDialectDefinition.Sqlite, new LiteDataSqlBuilder().Definition);
		Assert.IsAssignableFrom<DataSqlBuilder>(new LiteDataSqlBuilder());
	}

	private sealed class PipeDialect : SqliteDialect
	{
		public override int MaxInClauseValues => 2;

		public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right)
		{
			ArgumentNullException.ThrowIfNull(writer);
			writer.Write("PIPE(").Write(left).Write(", ").Write(right).Write(')');
		}
	}

	[Fact]
	public void CustomDialect_OverridesOneHookAndOneDatum()
	{
		List<int> ids = [1, 2, 3];
		var builder = new DataSqlBuilder(new PipeDialect());

		SqlQueryResult result = builder.BuildSelect(
			DataQuery.For<GoldenOrder>().Where(o => o.Name + o.Note == "x" && ids.Contains(o.Id)).Select(o => o.Id));

		Assert.Contains("(PIPE(t0.\"Name\", t0.\"Note\") = @p0)", result.Sql, StringComparison.Ordinal);
		Assert.Contains("((t0.\"Id\" IN (@p1, @p2)) OR (t0.\"Id\" IN (@p3)))", result.Sql, StringComparison.Ordinal);
		Assert.Equal(SqlDialect.SQLite, builder.Dialect);
	}

	private sealed class DerivedSqlServer : SqlServerDialect;

	private sealed class DerivedPostgreSql : PostgreSqlDialect;

	private sealed class DerivedMySql : MySqlDialect;

	private sealed class DerivedOracle : OracleDialect;

	private sealed class DerivedSqlite : SqliteDialect;

	[Theory]
	[MemberData(nameof(SqlGoldenTests.Dialects), MemberType = typeof(SqlGoldenTests))]
	public void DerivedDialectWithoutOverrides_MatchesTheBuiltIn(string dialect)
	{
		SqlDialectDefinition derived = dialect switch
		{
			"Ms" => new DerivedSqlServer(),
			"Postgre" => new DerivedPostgreSql(),
			"My" => new DerivedMySql(),
			"Oracle" => new DerivedOracle(),
			_ => new DerivedSqlite(),
		};

		SqlGoldenTests.AssertMatchesApproved(dialect, SqlGoldenTests.Render(options => new DataSqlBuilder(derived, options)));
	}

	[Fact]
	public void OrChain_IsWrittenOnce() => OnLargeStack(() => AssertLinear(terms =>
	{
		ParameterExpression order = Expression.Parameter(typeof(GoldenOrder), "o");
		Expression? body = null;
		for (int i = 0; i < terms; i++)
		{
			Expression term = Expression.Equal(Expression.Property(order, nameof(GoldenOrder.Quantity)), Expression.Constant(i));
			body = body is null ? term : Expression.OrElse(body, term);
		}

		return DataQuery.For<GoldenOrder>().Where(Expression.Lambda<Func<GoldenOrder, bool>>(body!, order)).Select(o => o.Id);
	}));

	[Fact]
	public void NestedConcat_IsWrittenOnce() => OnLargeStack(() => AssertLinear(terms =>
	{
		MethodInfo concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
		ParameterExpression order = Expression.Parameter(typeof(GoldenOrder), "o");
		Expression text = Expression.Property(order, nameof(GoldenOrder.Name));
		for (int i = 0; i < terms; i++)
		{
			text = Expression.Add(text, Expression.Constant("a"), concat);
		}

		Expression body = Expression.Equal(text, Expression.Constant("x"));
		return DataQuery.For<GoldenOrder>().Where(Expression.Lambda<Func<GoldenOrder, bool>>(body, order)).Select(o => o.Id);
	}));

	[Fact]
	public void RightJoin_OnSqlite_Throws()
	{
		NotSupportedException exception = Assert.Throws<NotSupportedException>(() => new LiteDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>().RightJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select(o => o.Id)));

		Assert.Equal("SQLite does not support 'Right' joins. Use INNER JOIN, LEFT JOIN, or CROSS JOIN instead.", exception.Message);
	}

	// A tree twice as large costs about twice as much to write: a cost per node that grew with the tree (writing the text
	// again at each node) would make it four times as much.
	private static void AssertLinear(Func<int, IDataQuery<GoldenOrder, int>> query)
	{
		var builder = new LiteDataSqlBuilder();
		_ = builder.BuildSelect(query(100));

		long half = Allocated(query(5_000));
		long full = Allocated(query(10_000));

		Assert.InRange(full, half, (long)(2.5 * half));

		long Allocated(IDataQuery<GoldenOrder, int> built)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			_ = builder.BuildSelect(built);
			return GC.GetAllocatedBytesForCurrentThread() - before;
		}
	}

	private static void OnLargeStack(Action body)
	{
		ExceptionDispatchInfo? failure = null;
		var thread = new Thread(
			() =>
			{
				try
				{
					body();
				}
				catch (Exception exception)
				{
					failure = ExceptionDispatchInfo.Capture(exception);
				}
			},
			maxStackSize: 256 * 1024 * 1024);
		thread.Start();
		thread.Join();
		failure?.Throw();
	}
}
