namespace System.Data.Tests;

public sealed class DataCommandInterceptorOptionsTests
{
    [Fact]
    public void Default_EnableSensitiveDataLogging_Should_Be_False()
    {
        var options = new DataCommandInterceptorOptions();
        Assert.False(options.EnableSensitiveDataLogging);
    }

    [Fact]
    public void Default_CategoryName_Should_Be_Null()
    {
        var options = new DataCommandInterceptorOptions();
        Assert.Null(options.CategoryName);
    }

    [Fact]
    public void Default_SlowCommandThreshold_Should_Be_Null()
    {
        var options = new DataCommandInterceptorOptions();
        Assert.Null(options.SlowCommandThreshold);
    }

    [Fact]
    public void EnableSensitiveDataLogging_Should_Be_Settable()
    {
        var options = new DataCommandInterceptorOptions { EnableSensitiveDataLogging = true };
        Assert.True(options.EnableSensitiveDataLogging);
    }

    [Fact]
    public void CategoryName_Should_Be_Settable()
    {
        var options = new DataCommandInterceptorOptions { CategoryName = "MyApp.Database" };
        Assert.Equal("MyApp.Database", options.CategoryName);
    }

    [Fact]
    public void SlowCommandThreshold_Should_Be_Settable()
    {
        var options = new DataCommandInterceptorOptions { SlowCommandThreshold = TimeSpan.FromSeconds(2) };
        Assert.Equal(TimeSpan.FromSeconds(2), options.SlowCommandThreshold);
    }

    [Fact]
    public void Options_Should_Support_Reset_To_Defaults()
    {
        var options = new DataCommandInterceptorOptions
        {
            EnableSensitiveDataLogging = true,
            CategoryName = "Test",
            SlowCommandThreshold = TimeSpan.FromMinutes(1)
        };

        options.EnableSensitiveDataLogging = false;
        options.CategoryName = null;
        options.SlowCommandThreshold = null;

        Assert.False(options.EnableSensitiveDataLogging);
        Assert.Null(options.CategoryName);
        Assert.Null(options.SlowCommandThreshold);
    }
}
