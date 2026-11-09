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
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateOnly>("\"not a date\"", s_french));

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
	[InlineData(10, 30, 5, 250, "\"10:30:05.25\"")]
	public void Time_IsWrittenIso(int hour, int minute, int second, int millisecond, string expected) =>
		Assert.Equal(expected, JsonSerializer.Serialize(new TimeOnly(hour, minute, second, millisecond), s_french));

	[Theory]
	[InlineData("\"10:30:00\"")]
	[InlineData("\"10:30:00.0000000\"")]
	[InlineData("\"10:30\"")]
	public void Time_IsReadFromIsoOrTheCulture(string json) =>
		Assert.Equal(new TimeOnly(10, 30), JsonSerializer.Deserialize<TimeOnly>(json, s_french));

	private static JsonSerializerOptions Options(CultureInfo culture) => new()
	{
		TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
		Converters = { new DateOnlyJsonConverter(culture), new TimeOnlyJsonConverter(culture) },
	};
}
