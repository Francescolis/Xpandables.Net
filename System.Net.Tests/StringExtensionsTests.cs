namespace System.Tests;

public sealed class StringExtensionsTests
{
    [Fact]
    public void SplitTypeName_PascalCase_SplitsIntoWords()
    {
        var result = "PascalCase".SplitTypeName();

        Assert.Equal("Pascal Case", result);
    }

    [Fact]
    public void SplitTypeName_CamelCase_SplitsIntoWords()
    {
        var result = "camelCase".SplitTypeName();

        Assert.Equal("camel Case", result);
    }

    [Fact]
    public void SplitTypeName_WithDigits_SplitsCorrectly()
    {
        var result = "IPv4Address".SplitTypeName();

        Assert.Equal("I Pv4 Address", result);
    }

    [Fact]
    public void SplitTypeName_SingleWord_ReturnsSame()
    {
        var result = "Single".SplitTypeName();

        Assert.Equal("Single", result);
    }

    [Fact]
    public void SplitTypeName_NullValue_ThrowsArgumentNullException()
    {
        string? value = null;

        Assert.Throws<ArgumentNullException>(() => value!.SplitTypeName());
    }

    [Fact]
    public void SplitTypeName_AcronymSequence_SplitsCorrectly()
    {
        var result = "XMLParser".SplitTypeName();

        Assert.Equal("XML Parser", result);
    }

    [Fact]
    public void SplitTypeName_LowercaseOnly_ReturnsOriginal()
    {
        var result = "lowercase".SplitTypeName();

        Assert.Equal("lowercase", result);
    }

    [Fact]
    public void SplitTypeName_UppercaseOnly_ReturnsOriginal()
    {
        var result = "UPPERCASE".SplitTypeName();

        Assert.Equal("UPPERCASE", result);
    }
}
