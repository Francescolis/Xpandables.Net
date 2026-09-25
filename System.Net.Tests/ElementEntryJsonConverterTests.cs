using System.Collections;
using System.Text.Json;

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
}
