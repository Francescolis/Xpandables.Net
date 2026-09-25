using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace System.Data.Tests;

/// <summary>
/// Predicates over joined entities are combined without building a delegate type at run time: the combined
/// lambda takes the delegate type of the typed lambda that names every joined entity.
/// </summary>
public sealed class DataQueryJoinedPredicateTests
{
	[Theory]
	[InlineData(nameof(DataQueryBuilder<PredicateEntity>.Where), 1)]
	[InlineData(nameof(DataQueryBuilder<PredicateEntity>.Where), 2)]
	[InlineData(nameof(DataQueryBuilder<PredicateEntity>.Where), 3)]
	[InlineData(nameof(DataQueryBuilder<PredicateEntity>.OrWhere), 1)]
	[InlineData(nameof(DataQueryBuilder<PredicateEntity>.WhereNot), 1)]
	public void TheJoinedOverloads_NeedNoDynamicCode(string name, int joins)
	{
		MethodInfo method = Assert.Single(
			typeof(DataQueryBuilder<PredicateEntity>).GetMethods(),
			m => m.Name == name && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == joins);

		Assert.Null(method.GetCustomAttribute<RequiresDynamicCodeAttribute>());
	}

	[Fact]
	public void ABasePredicateThenAJoinedOne_TakeTheJoinedDelegateType()
	{
		DataQuery<PredicateEntity, PredicateEntity> query = DataQuery.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.Where(e => e.Id == 1)
			.Where<JoinedEntity>((e, j) => j.Label == "x")
			.Build();

		Assert.Equal(typeof(Func<PredicateEntity, JoinedEntity, bool>), query.Predicate!.Type);
	}

	[Fact]
	public void AWiderPredicateAfterANarrowerOne_TakesTheWiderDelegateType()
	{
		DataQuery<PredicateEntity, PredicateEntity> query = DataQuery.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.InnerJoin<OtherJoinedEntity>((e, o) => e.Id == o.OwnerId)
			.Where<OtherJoinedEntity>((e, o) => o.Code == "c")
			.Where<JoinedEntity, OtherJoinedEntity>((e, j, o) => j.Label == o.Code)
			.Build();

		Assert.Equal(typeof(Func<PredicateEntity, JoinedEntity, OtherJoinedEntity, bool>), query.Predicate!.Type);

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(query);
		Assert.Contains("t2.[Code] = @p0", result.Sql, StringComparison.Ordinal);
		Assert.Contains("t1.[Label] = t2.[Code]", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void ANarrowerPredicateAfterAWiderOne_KeepsTheWiderDelegateType()
	{
		DataQuery<PredicateEntity, PredicateEntity> query = DataQuery.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.InnerJoin<OtherJoinedEntity>((e, o) => e.Id == o.OwnerId)
			.Where<JoinedEntity, OtherJoinedEntity>((e, j, o) => j.Label == o.Code)
			.OrWhere<OtherJoinedEntity>((e, o) => o.Code == "c")
			.WhereNot(e => e.Id == 3)
			.Build();

		Assert.Equal(typeof(Func<PredicateEntity, JoinedEntity, OtherJoinedEntity, bool>), query.Predicate!.Type);

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(query);
		Assert.Contains("t1.[Label] = t2.[Code]", result.Sql, StringComparison.Ordinal);
		Assert.Contains("t2.[Code] = @p0", result.Sql, StringComparison.Ordinal);
		Assert.Contains("NOT", result.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void ANegatedJoinedPredicate_KeepsItsDelegateType()
	{
		DataQuery<PredicateEntity, PredicateEntity> query = DataQuery.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.WhereNot<JoinedEntity>((e, j) => j.Label == "x")
			.Build();

		Assert.Equal(typeof(Func<PredicateEntity, JoinedEntity, bool>), query.Predicate!.Type);
	}

	// Without dynamic code (native AOT) this combination throws NotSupportedException naming the one-lambda
	// form; the AotProbe data-joins stage checks it, the switch being fixed for the process under CoreCLR.
	[Fact]
	public void PredicatesOverDifferentJoins_StillCombine_WhereDynamicCodeIsSupported()
	{
		DataQuery<PredicateEntity, PredicateEntity> query = DataQuery.For<PredicateEntity>()
			.InnerJoin<JoinedEntity>((e, j) => e.Id == j.OwnerId)
			.InnerJoin<OtherJoinedEntity>((e, o) => e.Id == o.OwnerId)
			.Where<JoinedEntity>((e, j) => j.Label == "x")
			.Where<OtherJoinedEntity>((e, o) => o.Code == "c")
			.Build();

		Assert.Equal(3, query.Predicate!.Parameters.Count);

		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(query);
		Assert.Contains("t1.[Label] = @p0", result.Sql, StringComparison.Ordinal);
		Assert.Contains("t2.[Code] = @p1", result.Sql, StringComparison.Ordinal);
	}

	public sealed class OtherJoinedEntity
	{
		public int Id { get; set; }

		public int OwnerId { get; set; }

		public string? Code { get; set; }
	}
}
