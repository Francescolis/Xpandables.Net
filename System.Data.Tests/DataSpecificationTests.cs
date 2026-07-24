using System.Linq.Expressions;

namespace System.Data.Tests;

public sealed class DataSpecificationTests
{
    [Fact]
    public void For_Should_Create_Empty_Specification()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>().Build();

        Assert.Null(spec.Predicate);
        Assert.Empty(spec.OrderBy);
        Assert.Null(spec.Skip);
        Assert.Null(spec.Take);
		Assert.Null(spec.Top);
        Assert.Empty(spec.Joins);
        Assert.Empty(spec.GroupBy);
        Assert.False(spec.IsDistinct);
        Assert.Null(spec.Source);
    }

    [Fact]
    public void For_With_Source_Should_Set_Source()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>("vw_Active").Build();
        Assert.Equal("vw_Active", spec.Source);
    }

    [Fact]
    public void For_With_Null_Or_Whitespace_Source_Should_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>(null!));
        Assert.Throws<ArgumentException>(() => DataSpecification.For<TestEntity>(""));
        Assert.Throws<ArgumentException>(() => DataSpecification.For<TestEntity>("   "));
    }

    [Fact]
    public void Where_Should_Set_Predicate()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Where(e => e.Id > 0)
            .Build();

        Assert.NotNull(spec.Predicate);
    }

    [Fact]
    public void Where_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>().Where(null!));
    }

    [Fact]
    public void Where_Should_Combine_Multiple_Predicates()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Where(e => e.Id > 0)
            .Where(e => e.Name != null)
            .Build();

        Assert.NotNull(spec.Predicate);
    }

    [Fact]
    public void OrderBy_Should_Add_Ordering()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .OrderBy(e => e.Name)
            .Build();

        Assert.Single(spec.OrderBy);
        Assert.False(spec.OrderBy[0].Descending);
    }

    [Fact]
    public void OrderBy_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>().OrderBy<int>(null!));
    }

    [Fact]
    public void OrderByDescending_Should_Set_Descending()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .OrderByDescending(e => e.Id)
            .Build();

        Assert.Single(spec.OrderBy);
        Assert.True(spec.OrderBy[0].Descending);
    }

    [Fact]
    public void ThenBy_Should_Add_Second_Order()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .OrderBy(e => e.Name)
            .ThenBy(e => e.Id)
            .Build();

        Assert.Equal(2, spec.OrderBy.Count);
    }

    [Fact]
    public void Skip_Should_Set_Skip()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Skip(10)
            .Build();

        Assert.Equal(10, spec.Skip);
    }

    [Fact]
    public void Skip_Should_Throw_For_Negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSpecification.For<TestEntity>().Skip(-1));
    }

    [Fact]
    public void Take_Should_Set_Take()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Take(20)
            .Build();

        Assert.Equal(20, spec.Take);
    }

    [Fact]
    public void Take_Should_Throw_For_Negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSpecification.For<TestEntity>().Take(-5));
    }

    [Fact]
    public void Top_Should_Set_Top()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Top(20)
            .Build();

        Assert.Equal(20, spec.Top);
    }

    [Fact]
    public void Top_Should_Throw_For_Negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSpecification.For<TestEntity>().Top(-1));
    }

    [Fact]
    public void Top_Should_Not_Combine_With_Paging()
    {
        Assert.Throws<InvalidOperationException>(() => DataSpecification.For<TestEntity>().Top(10).Skip(1));
        Assert.Throws<InvalidOperationException>(() => DataSpecification.For<TestEntity>().Top(10).Take(1));
        Assert.Throws<InvalidOperationException>(() => DataSpecification.For<TestEntity>().Top(10).Page(1, 1));
    }

    [Fact]
    public void Build_Should_Snapshot_Builder_Collections()
    {
        DataSpecificationBuilder<TestEntity> builder = DataSpecification.For<TestEntity>()
            .OrderBy(e => e.Id);
        DataSpecification<TestEntity, TestEntity> spec = builder.Build();

        builder.OrderBy(e => e.Name);

        Assert.Single(spec.OrderBy);
    }

    [Fact]
    public void Page_Should_Calculate_Skip_And_Take()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Page(2, 15)
            .Build();

        Assert.Equal(30, spec.Skip);
        Assert.Equal(15, spec.Take);
    }

    [Fact]
    public void Page_Should_Throw_For_Negative_Index()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSpecification.For<TestEntity>().Page(-1, 10));
    }

    [Fact]
    public void Page_Should_Throw_For_Zero_PageSize()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DataSpecification.For<TestEntity>().Page(0, 0));
    }

    [Fact]
    public void Select_Should_Set_Selector()
    {
        var spec = DataSpecification.For<TestEntity>()
            .Select(e => new { e.Id, e.Name });

        Assert.NotNull(spec.Selector);
        Assert.NotEqual(SelectorEvaluation.Auto, spec.SelectorEvaluation);
    }

    [Fact]
    public void Select_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>().Select((Expression<Func<TestEntity, object?>>)null!));
    }

    [Fact]
    public void Build_Should_Create_Identity_Specification()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>().Build();

        Assert.NotNull(spec.Selector);
    }

    [Fact]
    public void Distinct_Should_Set_IsDistinct()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .Distinct()
            .Build();

        Assert.True(spec.IsDistinct);
    }

    [Fact]
    public void InnerJoin_Should_Add_Join()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .InnerJoin<RelatedEntity>((e, r) => e.Id == r.ParentId)
            .Build();

        Assert.Single(spec.Joins);
    }

    [Fact]
    public void LeftJoin_Should_Add_Join()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .LeftJoin<RelatedEntity>((e, r) => e.Id == r.ParentId)
            .Build();

        Assert.Single(spec.Joins);
    }

    [Fact]
    public void CrossJoin_Should_Add_Join()
    {
		DataSpecification<TestEntity, TestEntity> spec = DataSpecification.For<TestEntity>()
            .CrossJoin<RelatedEntity>()
            .Build();

        Assert.Single(spec.Joins);
    }

    [Fact]
    public void GroupBy_Should_Add_Grouping()
    {
        var spec = DataSpecification.For<TestEntity>()
            .GroupBy(e => e.Name)
            .Select(e => new { e.Name, Count = 1 });

        Assert.Single(spec.GroupBy);
    }

    [Fact]
    public void GroupBy_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>().GroupBy<object>(null!));
    }

    [Fact]
    public void Having_Should_Set_Having()
    {
        var spec = DataSpecification.For<TestEntity>()
            .GroupBy(e => e.Name)
            .Having(e => e.Id > 0)
            .Select(e => new { e.Name, Count = 1 });

        Assert.NotNull(spec.Having);
    }

    [Fact]
    public void Having_Should_Throw_For_Null()
    {
        Assert.Throws<ArgumentNullException>(() => DataSpecification.For<TestEntity>().Having(null!));
    }

    [Fact]
    public void Select_With_Multiple_Joins_Should_Accept_MultiParam_Selector()
    {
		DataSpecification<TestEntity, string> spec = DataSpecification.For<TestEntity>()
            .InnerJoin<RelatedEntity>((e, r) => e.Id == r.ParentId)
            .Select<RelatedEntity, string>((e, r) => e.Name + r.Name);

        Assert.NotNull(spec.Selector);
    }
}

internal sealed class TestEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

internal sealed class RelatedEntity
{
    public int Id { get; set; }
    public int ParentId { get; set; }
    public string? Name { get; set; }
}
