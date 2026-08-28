using System.Globalization;
using System.Text.Json;

namespace System.Net.Tests;

/// <summary>
/// Locks the culture-independence of the <see cref="DateOnly"/> JSON converters.
/// <para>
/// Regression: dates were written with <see cref="CultureInfo.CurrentCulture"/>, so a request served
/// under a French culture persisted <c>15/05/1990</c> into the outbox; the background processor that
/// read it back ran under the machine culture and could not parse it, dead-lettering the integration
/// event permanently ("The value '15/05/1990' is not a valid date in the current culture").
/// A serialized date must never depend on who happened to write it.
/// </para>
/// </summary>
public sealed class DateOnlyJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new DateOnlyJsonConverter(), new NullableDateOnlyJsonConverter() }
    };

    [Fact]
    public void Serialize_WritesIso8601_WhateverTheCulture()
    {
        DateOnly date = new(1990, 5, 15);

        string french = WithCulture("fr-FR", () => JsonSerializer.Serialize(date, Options));
        string invariant = WithCulture("", () => JsonSerializer.Serialize(date, Options));
        string american = WithCulture("en-US", () => JsonSerializer.Serialize(date, Options));

        Assert.Equal("\"1990-05-15\"", french);
        Assert.Equal(french, invariant);
        Assert.Equal(french, american);
    }

    /// <summary>The exact failure that dead-lettered events: write under fr-FR, read on another thread.</summary>
    [Fact]
    public void WrittenUnderOneCulture_ReadsBackUnderAnother()
    {
        DateOnly date = new(1990, 5, 15);

        string json = WithCulture("fr-FR", () => JsonSerializer.Serialize(date, Options));
        DateOnly roundTripped = WithCulture("", () => JsonSerializer.Deserialize<DateOnly>(json, Options));

        Assert.Equal(date, roundTripped);
    }

    [Fact]
    public void NullableRoundTrip_IsCultureIndependent()
    {
        DateOnly? date = new DateOnly(2026, 12, 31);

        string json = WithCulture("fr-FR", () => JsonSerializer.Serialize(date, Options));
        DateOnly? roundTripped = WithCulture("en-US", () => JsonSerializer.Deserialize<DateOnly?>(json, Options));

        Assert.Equal("\"2026-12-31\"", json);
        Assert.Equal(date, roundTripped);
    }

    /// <summary>Rows persisted before the fix must keep deserializing rather than dead-lettering again.</summary>
    [Theory]
    [InlineData("15/05/1990")]
    [InlineData("1990-05-15")]
    [InlineData("05/15/1990")]
    public void LegacyCultureFormats_StillParse(string legacy)
    {
        DateOnly result = WithCulture("fr-FR", () => JsonSerializer.Deserialize<DateOnly>($"\"{legacy}\"", Options));

        Assert.Equal(1990, result.Year);
        Assert.Equal(5, result.Month);
        Assert.Equal(15, result.Day);
    }

    [Fact]
    public void EmptyString_ReadsAsDefaultOrNull()
    {
        Assert.Equal(default, JsonSerializer.Deserialize<DateOnly>("\"\"", Options));
        Assert.Null(JsonSerializer.Deserialize<DateOnly?>("\"\"", Options));
    }

    [Fact]
    public void Garbage_IsRejected()
    {
        Assert.Throws<ComponentModel.DataAnnotations.ValidationException>(
            () => JsonSerializer.Deserialize<DateOnly>("\"not-a-date\"", Options));
    }

    private static T WithCulture<T>(string culture, Func<T> action)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture.Length == 0
                ? CultureInfo.InvariantCulture
                : new CultureInfo(culture);

            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
