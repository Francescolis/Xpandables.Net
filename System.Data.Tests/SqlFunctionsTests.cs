namespace System.Data.Tests;

public sealed class SqlFunctionsTests
{
    [Fact]
    public void Count_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Count());
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Count_WithColumn_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Count(42));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CountDistinct_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.CountDistinct("x"));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sum_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Sum(1.0m));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Avg_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Avg(1.0));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Min_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Min(100));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Max_Should_Throw_InvalidOperationException()
    {
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SqlFunctions.Max("value"));
        Assert.Contains("SQL translation marker", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
