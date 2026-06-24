using System.Globalization;

namespace System.Tests;

public sealed class StringExtensionsTests
{
    [Fact]
    public void StringFormat_WithCulture_OneArg_FormatsCorrectly()
    {
        var result = "Value: {0}".StringFormat(CultureInfo.InvariantCulture, 42);

        Assert.Equal("Value: 42", result);
    }

    [Fact]
    public void StringFormat_WithCulture_TwoArgs_FormatsCorrectly()
    {
        var result = "{0} and {1}".StringFormat(CultureInfo.InvariantCulture, "A", "B");

        Assert.Equal("A and B", result);
    }

    [Fact]
    public void StringFormat_WithCulture_ThreeArgs_FormatsCorrectly()
    {
        var result = "{0},{1},{2}".StringFormat(CultureInfo.InvariantCulture, "x", "y", "z");

        Assert.Equal("x,y,z", result);
    }

    [Fact]
    public void StringFormat_WithCulture_FourArgs_FormatsCorrectly()
    {
        var result = "{0}-{1}-{2}-{3}".StringFormat(CultureInfo.InvariantCulture, 1, 2, 3, 4);

        Assert.Equal("1-2-3-4", result);
    }

    [Fact]
    public void StringFormat_WithCulture_FiveArgs_FormatsCorrectly()
    {
        var result = "{0}{1}{2}{3}{4}".StringFormat(CultureInfo.InvariantCulture, "a", "b", "c", "d", "e");

        Assert.Equal("abcde", result);
    }

    [Fact]
    public void StringFormat_WithCulture_SixArgs_FormatsCorrectly()
    {
        var result = "{0}:{1}:{2}:{3}:{4}:{5}".StringFormat(CultureInfo.InvariantCulture, 1, 2, 3, 4, 5, 6);

        Assert.Equal("1:2:3:4:5:6", result);
    }

    [Fact]
    public void StringFormat_WithCulture_NullValue_ThrowsArgumentNullException()
    {
        string? value = null;

        Assert.Throws<ArgumentNullException>(() => value!.StringFormat(CultureInfo.InvariantCulture, "arg"));
    }

    [Fact]
    public void StringFormat_WithCulture_NullCulture_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => "{0}".StringFormat(null!, "arg"));
    }

    [Fact]
    public void StringFormat_InvariantCulture_OneArg_FormatsCorrectly()
    {
        var result = "Number: {0}".StringFormat(3.14);

        Assert.Contains("3.14", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_TwoArgs_FormatsCorrectly()
    {
        var result = "{0}-{1}".StringFormat("first", "second");

        Assert.Equal("first-second", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_ThreeArgs_FormatsCorrectly()
    {
        var result = "{0}+{1}+{2}".StringFormat(1, 2, 3);

        Assert.Equal("1+2+3", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_FourArgs_FormatsCorrectly()
    {
        var result = "{0}|{1}|{2}|{3}".StringFormat("a", "b", "c", "d");

        Assert.Equal("a|b|c|d", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_FiveArgs_FormatsCorrectly()
    {
        var result = "{0}:{1}:{2}:{3}:{4}".StringFormat(1, 2, 3, 4, 5);

        Assert.Equal("1:2:3:4:5", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_SixArgs_FormatsCorrectly()
    {
        var result = "{0},{1},{2},{3},{4},{5}".StringFormat(1, 2, 3, 4, 5, 6);

        Assert.Equal("1,2,3,4,5,6", result);
    }

    [Fact]
    public void StringFormat_InvariantCulture_NullValue_ThrowsArgumentNullException()
    {
        string? value = null;

        Assert.Throws<ArgumentNullException>(() => value!.StringFormat("arg"));
    }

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
