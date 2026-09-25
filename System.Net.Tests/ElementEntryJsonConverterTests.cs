using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Net.Tests;

public sealed class ElementEntryJsonConverterTests
{
	private static readonly JsonSerializerOptions Options = new()
	{
		Converters = { new ElementEntryJsonConverterFactory() },
		TypeInfoResolver = ElementEntryContext.Default
	};

	[Theory]
	[InlineData("""{"key":"k","values":["a","b"]}""")]
	[InlineData("""{"Key":"k","Values":["a","b"]}""")]
	[InlineData("""{"KEY":"k","VALUES":["a","b"]}""")]
	[InlineData("""{"kEy":"k","vAlUeS":["a","b"]}""")]
	public void Read_MatchesPropertyNamesWhateverTheCasing(string json)
	{
		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal(new[] { "a", "b" }, entry.Values.ToArray());
	}

	[Theory]
	[InlineData("""{"Values":"v","KEY":"k"}""")]
	[InlineData("""{"values":"v","key":"k"}""")]
	public void Read_SingleStringValue_WhateverTheCasingAndOrder(string json)
	{
		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal("v", entry.Values.ToString());
	}

	[Fact]
	public void Read_SkipsUnknownPropertiesWithNestedValues()
	{
		const string json = """{"meta":{"key":"wrong","values":"wrong"},"key":"k","values":["v",["x"]]}""";

		ElementEntry entry = JsonSerializer.Deserialize<ElementEntry>(json, Options)!;

		Assert.Equal("k", entry.Key);
		Assert.Equal(new[] { "v" }, entry.Values.ToArray());
	}

	public static TheoryData<string> Contexts => ["entry", "collection"];

	private static JsonTypeInfo<ElementEntry> EntryTypeInfo(string context) =>
		context == "entry" ? ElementEntryContext.Default.ElementEntry : ElementCollectionContext.Default.ElementEntry;

	[Theory]
	[MemberData(nameof(Contexts))]
	public void PublicContexts_RoundTripAnEntry(string context)
	{
		JsonTypeInfo<ElementEntry> typeInfo = EntryTypeInfo(context);

		foreach (ElementEntry original in new[] { new ElementEntry("k", "v"), new ElementEntry("k", new[] { "a", "b" }) })
		{
			string json = JsonSerializer.Serialize(original, typeInfo);
			ElementEntry restored = JsonSerializer.Deserialize(json, typeInfo)!;

			Assert.Equal(original.Key, restored.Key);
			Assert.Equal(original.Values.ToArray(), restored.Values.ToArray());
		}
	}

	[Theory]
	[InlineData("""{"key":"a","values":[]}""")]
	[InlineData("""{"key":"a","values":[1]}""")]
	[InlineData("""{"key":"a"}""")]
	public void Read_EntryWithoutValues_ThrowsJsonException(string json) =>
		Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ElementEntry>(json, Options));

	[Fact]
	public void ElementCollection_WritesEveryEntryWithAnArrayOfValues()
	{
		ElementCollection collection = [];
		collection.Add("email", "Required", "Invalid");
		collection.Add("name", "Too long");
		JsonSerializerOptions compact = new() { TypeInfoResolver = ElementCollectionContext.Default };

		Assert.Equal(
			"""[{"key":"email","values":["Required","Invalid"]},{"key":"name","values":["Too long"]}]""",
			JsonSerializer.Serialize(collection, compact));
	}
}
