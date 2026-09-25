namespace System.Tests;

public sealed class TextGeneratorTests
{
    [Fact]
    public void Generate_DefaultLookup_ReturnsStringOfSpecifiedLength()
    {
        var result = TextGenerator.Generate(10);

        Assert.Equal(10, result.Length);
    }

    [Fact]
    public void Generate_Length1_ReturnsSingleCharacter()
    {
        var result = TextGenerator.Generate(1);

        Assert.Single(result);
    }

    [Fact]
    public void Generate_MaxLength_Usize()
    {
        var result = TextGenerator.Generate(ushort.MaxValue);

        Assert.Equal(ushort.MaxValue, result.Length);
    }

    [Fact]
    public void Generate_LengthZero_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextGenerator.Generate(0));
    }

    [Fact]
    public void Generate_NegativeLength_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextGenerator.Generate(-1));
    }

    [Fact]
    public void Generate_WithCustomLookup_ReturnsStringFromCustomChars()
    {
        var result = TextGenerator.Generate(5, "ABC");

        Assert.Equal(5, result.Length);
        Assert.All(result, c => Assert.Contains(c, "ABC"));
    }

    [Fact]
    public void Generate_WithCustomLookup_AllCharactersAreFromLookup()
    {
        const string lookup = "ABCDEF123456";
        var result = TextGenerator.Generate(100, lookup);

        Assert.All(result, c => Assert.Contains(c, lookup));
    }

    [Fact]
    public void Generate_WithCustomLookup_NullLookup_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => TextGenerator.Generate(5, null!));
    }

    [Fact]
    public void Generate_WithCustomLookup_EmptyLookup_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TextGenerator.Generate(5, string.Empty));
    }

    [Fact]
    public void Generate_WithCustomLookup_WhitespaceLookup_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TextGenerator.Generate(5, "   "));
    }

    [Fact]
    public void Generate_ProducesDifferentResultsEachCall()
    {
        var result1 = TextGenerator.Generate(20);
        var result2 = TextGenerator.Generate(20);

        Assert.NotEqual(result1, result2);
    }

    [Fact]
    public void Generate_DefaultLookup_ContainsExpectedCharacters()
    {
        Assert.Contains("a", TextGenerator.LookupCharacters);
        Assert.Contains("Z", TextGenerator.LookupCharacters);
        Assert.Contains("0", TextGenerator.LookupCharacters);
        Assert.Contains("!", TextGenerator.LookupCharacters);
    }

    [Fact]
    public void LookupCharacters_NonAsciiTail_IsDecodedAsIntended()
    {
        // Code points, not literals, so the assertion does not depend on how this file is encoded.
        // Intended: e-grave, c-cedilla, a-grave, a-grave, micro sign, pound sign, diaeresis, section sign.
        int[] nonAscii = [.. TextGenerator.LookupCharacters.Where(static c => c > 0x7F).Select(static c => (int)c)];

        Assert.Equal([0xE8, 0xE7, 0xE0, 0xE0, 0xB5, 0xA3, 0xA8, 0xA7], nonAscii);
        Assert.EndsWith("/.?", TextGenerator.LookupCharacters, StringComparison.Ordinal);
    }

    [Fact]
    public void Generate_DefaultLookup_AllCharactersAreFromLookupAndLengthMatches()
    {
        string result = TextGenerator.Generate(1000);

        Assert.Equal(1000, result.Length);
        Assert.All(result, c => Assert.Contains(c, TextGenerator.LookupCharacters));
    }

    [Fact]
    public void Generate_SingleCharacterLookup_RepeatsThatCharacter()
    {
        Assert.Equal("xxxx", TextGenerator.Generate(4, "x"));
    }
}
