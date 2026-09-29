using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Data.Tests;

/// <summary>The SQL builders and the query builder run under Native AOT without dynamic code.</summary>
public sealed class NativeAotReadinessTests
{
	[Theory]
	[InlineData(typeof(DataSqlBuilder))]
	[InlineData(typeof(MsDataSqlBuilder))]
	[InlineData(typeof(MyDataSqlBuilder))]
	[InlineData(typeof(OracleDataSqlBuilder))]
	[InlineData(typeof(LiteDataSqlBuilder))]
	[InlineData(typeof(PostgreDataSqlBuilder))]
	[InlineData(typeof(DataSqlBuilderFactory))]
	public void Builders_AreNotRequiresDynamicCode(Type builder) =>
		Assert.Null(builder.GetCustomAttribute<RequiresDynamicCodeAttribute>());

	[Fact]
	public void JoinedWhereOverloads_AreNotRequiresDynamicCode()
	{
		MethodInfo[] predicates = [.. typeof(DataQueryBuilder<Person>).GetMethods()
			.Where(method => method.Name is "Where" or "OrWhere" or "WhereNot")];

		Assert.Equal(8, predicates.Length);
		Assert.All(predicates, method => Assert.Null(method.GetCustomAttribute<RequiresDynamicCodeAttribute>()));
	}

	[Fact]
	public void DecimalOperators_AreRooted()
	{
		MethodInfo[] entryPoints = [.. typeof(DataQuery).GetMethods(BindingFlags.Public | BindingFlags.Static)
			.Where(method => method.Name == nameof(DataQuery.For))];

		Assert.NotEmpty(entryPoints);
		Assert.All(entryPoints, method => Assert.Contains(
			method.GetCustomAttributes<DynamicDependencyAttribute>(),
			dependency => dependency.Type == typeof(decimal)
				&& dependency.MemberTypes.HasFlag(DynamicallyAccessedMemberTypes.PublicMethods)));
	}

	[Fact]
	public void JoinedPredicates_CombineAndNegate()
	{
		IDataQuery<Person, Person> query = DataQuery.For<Person>()
			.InnerJoin<Order>((p, o) => p.Id == o.PersonId)
			.Where(p => p.Id > 0)
			.WhereNot<Order>((p, o) => o.Name == "x")
			.OrWhere<Order>((p, o) => o.Id == 1)
			.Build();

		string sql = new LiteDataSqlBuilder().BuildSelect(query).Sql;

		Assert.Contains("NOT", sql, StringComparison.Ordinal);
		Assert.Contains(" OR ", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void PredicatesOverDifferentJoins_AcrossCalls_Throw()
	{
		DataQueryBuilder<Person> builder = DataQuery.For<Person>()
			.InnerJoin<Order>((p, o) => p.Id == o.PersonId)
			.InnerJoin<Category>((p, c) => p.Id == c.Id)
			.Where<Order>((p, o) => o.Id > 0);

		Assert.Throws<NotSupportedException>(() => builder.Where<Category>((p, c) => c.Id > 0).Build());
	}
}
