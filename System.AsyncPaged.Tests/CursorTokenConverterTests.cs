/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Globalization;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Covers cursor token formatting and parsing after the reflection conversion engine was removed from that path.
/// </summary>
/// <remarks>
/// <para>Token conversion used to run through <c>ChangeTypeNullable(value, cursorType, culture)</c>, whose
/// implementation reaches <c>MakeGenericType</c>, <c>Activator.CreateInstance</c>, <c>TypeDescriptor.GetConverter</c>
/// and reflection-based <c>JsonSerializer</c>. None of those survive trimming or AOT compilation, and the public
/// entry points suppressed IL2026/IL3050 unconditionally, so a published app failed at run time instead of at
/// build time.</para>
/// <para>These tests pin the replacement: every scalar a cursor key can reasonably be, parsed invariantly, plus
/// an actionable failure for anything else.</para>
/// </remarks>
public sealed class CursorTokenConverterTests
{
    private sealed record Item(int Id, string Name);

    private enum Rank
    {
        Bronze = 0,
        Gold = 1
    }

    [Fact]
    public void Int32_RoundTrips()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, int>(item => item.Id);

        Assert.Equal("42", options.FormatToken(42));
        Assert.Equal(42, options.ParseToken("42"));
    }

    [Fact]
    public void String_RoundTripsWithoutAlteration()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, string>(item => item.Name);

        Assert.Equal("a b/c", options.FormatToken("a b/c"));
        Assert.Equal("a b/c", options.ParseToken("a b/c"));
    }

    [Fact]
    public void Guid_RoundTrips()
    {
        Guid value = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        CursorOptions<Item> options = CursorOptions.Create<Item, Guid>(item => Guid.Empty);

        string? token = options.FormatToken(value);

        Assert.Equal(value, options.ParseToken(token));
    }

    [Fact]
    public void Enum_RoundTrips()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, Rank>(item => Rank.Bronze);

        string? token = options.FormatToken(Rank.Gold);

        Assert.Equal(Rank.Gold, options.ParseToken(token));
    }

    [Fact]
    public void DateTimeOffset_RoundTrips()
    {
        DateTimeOffset value = new(2026, 8, 9, 13, 45, 30, TimeSpan.Zero);
        CursorOptions<Item> options = CursorOptions.Create<Item, DateTimeOffset>(item => DateTimeOffset.MinValue);

        string? token = options.FormatToken(value);

        Assert.Equal(value, options.ParseToken(token));
    }

    [Fact]
    public void NullableInt_RoundTripsAndPreservesNull()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, int?>(item => item.Id);

        Assert.Equal("7", options.FormatToken(7));
        Assert.Equal(7, options.ParseToken("7"));
        Assert.Null(options.FormatToken(null));
        Assert.Null(options.ParseToken(null));
    }

    [Fact]
    public void Decimal_ParsesInvariantlyRegardlessOfAmbientCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;

        try
        {
            // A cursor token is issued by one machine and presented back to another. Under a culture that
            // uses ',' as the decimal separator, a culture-sensitive parse would reject — or worse,
            // silently misread — a token that an invariant machine emitted.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            CursorOptions<Item> options = CursorOptions.Create<Item, decimal>(item => 0m);

            Assert.Equal("1.5", options.FormatToken(1.5m));
            Assert.Equal(1.5m, options.ParseToken("1.5"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void UnsupportedCursorType_FailsWithAnActionableMessage()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, Uri>(item => new Uri("https://example.test"));

        NotSupportedException exception = Assert.Throws<NotSupportedException>(
            () => options.ParseToken("https://example.test"));

        // The message has to name the escape hatch: the previous behaviour was to attempt an open-ended
        // reflective conversion that only failed once published.
        Assert.Contains("WithParser", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomParser_TakesPrecedenceOverTheBuiltInConversion()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, Uri>(
            item => new Uri("https://example.test"),
            formatter: uri => uri?.ToString(),
            parser: text => text is null ? null : new Uri(text));

        string? token = options.FormatToken(new Uri("https://example.test/a"));

        Assert.Equal("https://example.test/a", token);
        Assert.Equal(new Uri("https://example.test/a"), options.ParseToken(token));
    }

    [Fact]
    public void CustomFormatter_ReceivesTheTokenEvenWhenSuppliedAsAString()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, int>(
            item => item.Id,
            formatter: value => $"id:{value}");

        // Callers hand tokens back either as the original value or as the string form recovered from a
        // query string; both have to reach the custom formatter as TCursor.
        Assert.Equal("id:42", options.FormatToken(42));
        Assert.Equal("id:42", options.FormatToken("42"));
    }

    [Fact]
    public void CursorType_IsStillReported()
    {
        CursorOptions<Item> options = CursorOptions.Create<Item, int>(item => item.Id);

        Assert.Equal(typeof(int), options.CursorType);
    }
}
