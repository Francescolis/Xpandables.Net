using System.Linq.Expressions;

namespace System.Data.Tests;

public sealed class DataUpdaterTests
{
    [Fact]
    public void For_Should_Create_Empty_Updater()
    {
        var updater = DataUpdater.For<TestUpdaterEntity>();
        Assert.NotNull(updater);
        Assert.Empty(updater.Updates);
    }

    [Fact]
    public void SetProperty_Constant_Should_Add_Update()
    {
        var updater = DataUpdater.For<TestUpdaterEntity>();
        updater = updater.SetProperty(e => e.Name, "NewName");

        Assert.Single(updater.Updates);
        Assert.True(updater.Updates[0].IsConstant);
    }

    [Fact]
    public void SetProperty_Computed_Should_Add_Update()
    {
        var updater = DataUpdater.For<TestUpdaterEntity>();
        updater = updater.SetProperty(e => e.Count, e => e.Count + 1);

        Assert.Single(updater.Updates);
        Assert.False(updater.Updates[0].IsConstant);
    }

    [Fact]
    public void SetProperty_Chained_Should_Add_Multiple_Updates()
    {
        var updater = DataUpdater.For<TestUpdaterEntity>()
            .SetProperty(e => e.Name, "Updated")
            .SetProperty(e => e.Count, e => e.Count + 10);

        Assert.Equal(2, updater.Updates.Count);
    }

    [Fact]
    public void SetProperty_Constant_Should_Throw_For_Null_PropertyExpression()
    {
        Assert.Throws<ArgumentNullException>(() =>
            DataUpdater.For<TestUpdaterEntity>().SetProperty((Expression<Func<TestUpdaterEntity, string>>)null!, "val"));
    }

    [Fact]
    public void SetProperty_Computed_Should_Throw_For_Null_PropertyExpression()
    {
        Assert.Throws<ArgumentNullException>(() =>
            DataUpdater.For<TestUpdaterEntity>().SetProperty((Expression<Func<TestUpdaterEntity, string>>)null!, (Expression<Func<TestUpdaterEntity, string>>)null!));
    }

    [Fact]
    public void SetProperty_Computed_Should_Throw_For_Null_ValueExpression()
    {
        Assert.Throws<ArgumentNullException>(() =>
            DataUpdater.For<TestUpdaterEntity>().SetProperty(e => e.Name, (Expression<Func<TestUpdaterEntity, string>>)null!));
    }

    [Fact]
    public void Static_SetProperty_Constant_Creates_Updater()
    {
        var updater = DataUpdater.SetProperty((Expression<Func<TestUpdaterEntity, string>>)(e => e.Name), "Value");
        Assert.Single(updater.Updates);
    }

    [Fact]
    public void Static_SetProperty_Computed_Creates_Updater()
    {
        var updater = DataUpdater.SetProperty((Expression<Func<TestUpdaterEntity, string>>)(e => e.Name), (Expression<Func<TestUpdaterEntity, string>>)(e => e.Name + "!"));
        Assert.Single(updater.Updates);
    }

    [Fact]
    public void Static_SetProperty_Should_Throw_For_Null_Args()
    {
        Assert.Throws<ArgumentNullException>(() => DataUpdater.SetProperty((Expression<Func<TestUpdaterEntity, string>>)null!, "x"));
        Assert.Throws<ArgumentNullException>(() => DataUpdater.SetProperty((Expression<Func<TestUpdaterEntity, string>>)null!, (Expression<Func<TestUpdaterEntity, string>>)null!));
    }

    [Fact]
    public void Updates_Should_Return_Same_Reference()
    {
        var updater = DataUpdater.For<TestUpdaterEntity>();
        var updates1 = updater.Updates;
        var updates2 = updater.Updates;
        Assert.Same(updates1, updates2);
    }
}

internal sealed class TestUpdaterEntity
{
    public string? Name { get; set; }
    public int Count { get; set; }
}
