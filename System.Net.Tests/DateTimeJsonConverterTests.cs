using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Net.Tests;

/// <summary>Dates and times written as ISO 8601 and read back from ISO 8601 or from the format of a given culture — the
/// format persisted by applications that wrote them with that culture.</summary>
public sealed class DateTimeJsonConverterTests
{
	private static readonly JsonSerializerOptions s_french = Options(CultureInfo.GetCultureInfo("fr-FR"));

	[Fact]
	public void Date_IsWrittenIso() =>
		Assert.Equal("\"1990-05-15\"", JsonSerializer.Serialize(new DateOnly(1990, 5, 15), s_french));

	[Theory]
	[InlineData("\"1990-05-15\"")]
	[InlineData("\"15/05/1990\"")]
	public void Date_IsReadFromIsoOrTheCulture(string json) =>
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly>(json, s_french));

	[Fact]
	public void Date_OfTheInvariantCulture_IsRead() =>
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly>("\"05/15/1990\"", Options(CultureInfo.InvariantCulture)));

	[Fact]
	public void Date_Unreadable_Throws() =>
		Assert.DoesNotContain("not a date", Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>("\"not a date\"", s_french)).Message, StringComparison.Ordinal);

	[Fact]
	public void NullableDate_RoundTrips()
	{
		Assert.Equal("null", JsonSerializer.Serialize<DateOnly?>(null, s_french));
		Assert.Equal(new DateOnly(1990, 5, 15), JsonSerializer.Deserialize<DateOnly?>("\"15/05/1990\"", s_french));
	}

	[Fact]
	public void DictionaryKey_RoundTrips()
	{
		var value = new Dictionary<DateOnly, int> { [new DateOnly(1990, 5, 15)] = 1 };

		string json = JsonSerializer.Serialize(value, s_french);

		Assert.Equal("""{"1990-05-15":1}""", json);
		Assert.Equal(value, JsonSerializer.Deserialize<Dictionary<DateOnly, int>>(json, s_french));
	}

	[Theory]
	[InlineData(10, 30, 0, 0, "\"10:30:00\"")]
	[InlineData(10, 30, 5, 250, "\"10:30:05.2500000\"")]
	public void Time_IsWrittenIso(int hour, int minute, int second, int millisecond, string expected) =>
		Assert.Equal(expected, JsonSerializer.Serialize(new TimeOnly(hour, minute, second, millisecond), s_french));

	[Theory]
	[InlineData("\"10:30:00\"")]
	[InlineData("\"10:30:00.0000000\"")]
	[InlineData("\"10:30\"")]
	public void Time_IsReadFromIsoOrTheCulture(string json) =>
		Assert.Equal(new TimeOnly(10, 30), JsonSerializer.Deserialize<TimeOnly>(json, s_french));

	[Fact]
	public void Time_OfAnotherCulture_IsRead() =>
		Assert.Equal(new TimeOnly(10, 30), JsonSerializer.Deserialize<TimeOnly>("\"10:30 AM\"", Options(CultureInfo.GetCultureInfo("en-US"))));

	[Fact]
	public void Time_Unreadable_Throws() =>
		Assert.DoesNotContain("not a time", Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TimeOnly>("\"not a time\"", s_french)).Message, StringComparison.Ordinal);

	[Fact]
	public void TooLong_Throws() =>
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>($"\"{new string('1', 100)}\"", s_french));

	[Fact]
	public void Null_ForNonNullable_Throws()
	{
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>("null", s_french));
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TimeOnly>("null", s_french));
	}

	[Fact]
	public void Null_ForNullable_IsNull()
	{
		Assert.Null(JsonSerializer.Deserialize<DateOnly?>("null", s_french));
		Assert.Null(JsonSerializer.Deserialize<TimeOnly?>("null", s_french));
	}

	[Fact]
	public void NumberToken_Throws()
	{
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>("19900515", s_french));
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TimeOnly>("1030", s_french));
	}

	[Fact]
	public void NullCulture_Throws()
	{
		Assert.Throws<ArgumentNullException>(() => new DateOnlyJsonConverter(null!));
		Assert.Throws<ArgumentNullException>(() => new TimeOnlyJsonConverter(null!));
	}

	[Fact]
	public void TimeDictionaryKey_RoundTrips()
	{
		var value = new Dictionary<TimeOnly, int> { [new TimeOnly(10, 30, 5)] = 1 };

		string json = JsonSerializer.Serialize(value, s_french);

		Assert.Equal("""{"10:30:05":1}""", json);
		Assert.Equal(value, JsonSerializer.Deserialize<Dictionary<TimeOnly, int>>(json, s_french));
	}

	private static JsonSerializerOptions Options(CultureInfo culture) => new()
	{
		TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
		Converters = { new DateOnlyJsonConverter(culture), new TimeOnlyJsonConverter(culture) },
	};
}
