using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Tests;

public sealed class TimeOnlyJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new TimeOnlyJsonConverter(), new NullableTimeOnlyJsonConverter() }
    };

    [Fact]
    public void Serialize_TimeOnly_WritesString()
    {
        var time = new TimeOnly(14, 30, 0);
        var json = JsonSerializer.Serialize(time, Options);

        var expected = time.ToString(CultureInfo.CurrentCulture);
        Assert.Equal($"\"{expected}\"", json);
    }

    [Fact]
    public void Deserialize_ValidTime_ReturnsTimeOnly()
    {
        var time = new TimeOnly(9, 15, 0);
        var json = $"\"{time.ToString(CultureInfo.CurrentCulture)}\"";

        var result = JsonSerializer.Deserialize<TimeOnly>(json, Options);

        Assert.Equal(time, result);
    }

    [Fact]
    public void Deserialize_EmptyString_ReturnsDefault()
    {
        var result = JsonSerializer.Deserialize<TimeOnly>("\"\"", Options);

        Assert.Equal(default(TimeOnly), result);
    }

    [Fact]
    public void Deserialize_WhitespaceString_ReturnsDefault()
    {
        var result = JsonSerializer.Deserialize<TimeOnly>("\"   \"", Options);

        Assert.Equal(default(TimeOnly), result);
    }

    [Fact]
    public void Deserialize_InvalidTime_ThrowsValidationException()
    {
        var json = "\"not-a-time\"";

        Assert.Throws<ComponentModel.DataAnnotations.ValidationException>(() =>
            JsonSerializer.Deserialize<TimeOnly>(json, Options));
    }

    [Fact]
    public void Serialize_NullableTimeOnly_WithValue_WritesString()
    {
        TimeOnly? time = new TimeOnly(10, 0, 0);
        var json = JsonSerializer.Serialize(time, Options);

        var expected = time.Value.ToString(CultureInfo.CurrentCulture);
        Assert.Equal($"\"{expected}\"", json);
    }

    [Fact]
    public void Serialize_NullableTimeOnly_Null_WritesNull()
    {
        TimeOnly? time = null;
        var json = JsonSerializer.Serialize(time, Options);

        Assert.Equal("null", json);
    }

    [Fact]
    public void Deserialize_NullableTimeOnly_ValidTime_ReturnsValue()
    {
        var time = new TimeOnly(16, 45, 0);
        var json = $"\"{time.ToString(CultureInfo.CurrentCulture)}\"";

        var result = JsonSerializer.Deserialize<TimeOnly?>(json, Options);

        Assert.Equal(time, result);
    }

    [Fact]
    public void Deserialize_NullableTimeOnly_EmptyString_ReturnsNull()
    {
        var result = JsonSerializer.Deserialize<TimeOnly?>("\"\"", Options);

        Assert.Null(result);
    }

    [Fact]
    public void Deserialize_NullableTimeOnly_Whitespace_ReturnsNull()
    {
        var result = JsonSerializer.Deserialize<TimeOnly?>("\"   \"", Options);

        Assert.Null(result);
    }

    [Fact]
    public void Deserialize_NullableTimeOnly_Invalid_ThrowsValidationException()
    {
        var json = "\"bad-time\"";

        Assert.Throws<ComponentModel.DataAnnotations.ValidationException>(() =>
            JsonSerializer.Deserialize<TimeOnly?>(json, Options));
    }

    [Fact]
    public void Write_TimeOnly_NullWriter_ThrowsArgumentNullException()
    {
        var converter = new TimeOnlyJsonConverter();

        Assert.Throws<ArgumentNullException>(() =>
            converter.Write(null!, new TimeOnly(), Options));
    }

    [Fact]
    public void Write_NullableTimeOnly_NullWriter_ThrowsArgumentNullException()
    {
        var converter = new NullableTimeOnlyJsonConverter();

        Assert.Throws<ArgumentNullException>(() =>
            converter.Write(null!, new TimeOnly?(), Options));
    }
}
