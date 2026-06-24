
using System.Collections.Generic;
using System.Linq.Expressions;

namespace System.AsyncPaged.Tests;
public sealed class CursorOptionsTests
{
    private sealed record TestItem(int Id, string Name);

    [Fact]
    public void Create_WithDefaultParameters_SetsExpectedDefaults()
    {
        Expression<Func<TestItem, int>> selector = item => item.Id;
        CursorOptions<TestItem> options = CursorOptions.Create(selector);

        Assert.Same(selector, options.KeySelector);
        Assert.Equal(typeof(int), options.CursorType);
        Assert.Equal(CursorDirection.Forward, options.Direction);
        Assert.False(options.IsInclusive);
        Assert.Null(options.AppliedToken);
        Assert.NotNull(options.TokenFormatter);
        Assert.NotNull(options.TokenParser);
    }

    [Fact]
    public void Create_WithCustomDirectionAndInclusive_SetsProperties()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(
            item => item.Id,
            CursorDirection.Backward,
            isInclusive: true);

        Assert.Equal(CursorDirection.Backward, options.Direction);
        Assert.True(options.IsInclusive);
    }

    [Fact]
    public void Create_WithCustomFormatterAndParser_UsesProvidedDelegates()
    {
        Func<int, string?> formatter = value => $"val:{value}";
        Func<string?, int> parser = token => int.Parse(token!.Split(':')[1]);

        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(
            item => item.Id,
            formatter: formatter,
            parser: parser);

        Assert.Equal("val:42", options.FormatToken(42));
        Assert.Equal(42, options.ParseToken("val:42"));
    }

    [Fact]
    public void FormatToken_WithNull_ReturnsNull()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(item => item.Id);

        string? result = options.FormatToken(null);
        Assert.Null(result);
    }

    [Fact]
    public void ParseToken_WithNull_ReturnsNull()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(item => item.Id);

        object? result = options.ParseToken(null);
        Assert.Null(result);
    }

    [Fact]
    public void FormatAppliedToken_ReturnsFormattedAppliedToken()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(
            item => item.Id) with { AppliedToken = 99 };

        string? formatted = options.FormatAppliedToken();
        Assert.Equal("99", formatted);
    }

    [Fact]
    public void FormatAppliedToken_WhenNull_ReturnsNull()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(
            item => item.Id) with { AppliedToken = null };

        string? formatted = options.FormatAppliedToken();
        Assert.Null(formatted);
    }

    [Fact]
    public void Create_WithNullSelector_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CursorOptions.Create<TestItem, int>(null!));
    }

    [Fact]
    public void Builder_For_ReturnsBuilder()
    {
        CursorOptionsBuilder<TestItem> builder = CursorOptions.For<TestItem>();
        Assert.IsType<CursorOptionsBuilder<TestItem>>(builder);
    }

    [Fact]
    public void Builder_WithKey_ReturnsSecondStageBuilder()
    {
        CursorOptionsBuilder<TestItem, int> builder = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id);

        Assert.IsType<CursorOptionsBuilder<TestItem, int>>(builder);
    }

    [Fact]
    public void Builder_WithNullKey_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CursorOptions.For<TestItem>().WithKey<int>(null!));
    }

    [Fact]
    public void Builder_FluentConfiguration_BuildsCorrectOptions()
    {
        Func<int, string?> formatter = v => $"x{v}";
        Func<string?, int> parser = t => int.Parse(t![1..]);
        CursorOptions<TestItem> options = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .Backward()
            .Inclusive()
            .WithAppliedToken(100)
            .WithFormatter(formatter)
            .WithParser(parser)
            .Build();

        Assert.Equal(CursorDirection.Backward, options.Direction);
        Assert.True(options.IsInclusive);
        Assert.Equal(100, options.AppliedToken);
        Assert.Equal("x50", options.FormatToken(50));
        Assert.Equal(50, options.ParseToken("x50"));
    }

    [Fact]
    public void Builder_DirectionMethods_WorkCorrectly()
    {
        CursorOptions<TestItem> forward = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .Forward()
            .Build();
        Assert.Equal(CursorDirection.Forward, forward.Direction);

        CursorOptions<TestItem> backward = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .Backward()
            .Build();
        Assert.Equal(CursorDirection.Backward, backward.Direction);
    }

    [Fact]
    public void Builder_WithDirection_SetsDirection()
    {
        CursorOptions<TestItem> options = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .WithDirection(CursorDirection.Backward)
            .Build();
        Assert.Equal(CursorDirection.Backward, options.Direction);
    }

    [Fact]
    public void Builder_ImplicitConversionToCursorOptions()
    {
        CursorOptions<TestItem> options = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .Inclusive()
            .WithAppliedToken(7);

        Assert.True(options.IsInclusive);
        Assert.Equal(7, options.AppliedToken);
    }

    [Fact]
    public void Builder_ToCursorOptions_ReturnsConfiguredInstance()
    {
        CursorOptions<TestItem> options = CursorOptions.For<TestItem>()
            .WithKey(item => item.Id)
            .ToCursorOptions();

        Assert.NotNull(options.KeySelector);
        Assert.Equal(typeof(int), options.CursorType);
    }

    [Fact]
    public void Builder_WithNullFormatter_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CursorOptions.For<TestItem>()
                .WithKey(item => item.Id)
                .WithFormatter(null!));
    }

    [Fact]
    public void Builder_WithNullParser_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() =>
            CursorOptions.For<TestItem>()
                .WithKey(item => item.Id)
                .WithParser(null!));
    }

    [Fact]
    public void DefaultFormatter_ForInt_ReturnsStringRepresentation()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(item => item.Id);

        Assert.Equal("42", options.FormatToken(42));
        Assert.Equal("0", options.FormatToken(0));
        Assert.Equal("-1", options.FormatToken(-1));
    }

    [Fact]
    public void DefaultParser_ForInt_ParsesString()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, int>(item => item.Id);

        Assert.Equal(42, options.ParseToken("42"));
        Assert.Equal(0, options.ParseToken("0"));
        Assert.Equal(-1, options.ParseToken("-1"));
    }

    [Fact]
    public void DefaultFormatter_ForString_ReturnsString()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, string>(item => item.Name);

        Assert.Equal("hello", options.FormatToken("hello"));
        Assert.Null(options.FormatToken(null));
    }

    [Fact]
    public void DefaultParser_ForString_ReturnsString()
    {
        CursorOptions<TestItem> options = CursorOptions.Create<TestItem, string>(item => item.Name);

        Assert.Equal("hello", options.ParseToken("hello"));
        Assert.Null(options.ParseToken(null));
    }

    [Fact]
    public void Record_CopyConstructor_Works()
    {
        var original = CursorOptions.Create<TestItem, int>(item => item.Id);
        CursorOptions<TestItem> copy = original with { Direction = CursorDirection.Backward };

        Assert.Equal(CursorDirection.Backward, copy.Direction);
        Assert.Equal(CursorDirection.Forward, original.Direction);
    }
}
