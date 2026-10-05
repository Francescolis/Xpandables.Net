using System.Collections;
using System.Optionals;
using System.Text.Json;

namespace System.Net.Tests;

/// <summary>
/// Response headers copied pre-sized, a single value without an array; the collections' JSON compact, read and written
/// without intermediate copies.
/// </summary>
public sealed class CollectionJsonPassTests
{
	private static long LeastCost(Action run)
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			run();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		return least;
	}

	[Fact]
	public void ResponseHeaders_AreCopiedPresized_ASingleValueWithoutAnArray()
	{
		using var response = new HttpResponseMessage();
		foreach (string key in (string[])["x-a", "x-b", "x-c", "x-d", "x-e"])
		{
			response.Headers.TryAddWithoutValidation(key, "value");
		}

		response.Headers.TryAddWithoutValidation("x-many", ["1", "2"]);

		ElementCollection headers = response.Headers.ToElementCollection();

		Assert.Equal(6, headers.Count);
		Assert.Equal("1,2", headers["X-MANY"]!.Values.ToString());
		Assert.InRange(LeastCost(() => _ = response.Headers.ToElementCollection()), 1, 500);
	}

	[Fact]
	public void CollectionJson_IsCompact_AndReadsBack()
	{
		ElementCollection collection = [];
		collection.Add("a", "1");
		collection.Add("b", "2", "3");

		string json = JsonSerializer.Serialize(collection, ElementCollectionContext.Default.ElementCollection);
		ElementCollection back = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection)!;

		Assert.Equal("""[{"key":"a","values":["1"]},{"key":"b","values":["2","3"]}]""", json);
		Assert.Equal(collection, back);
		Assert.DoesNotContain('\n', collection.ToJsonString());
		Assert.DoesNotContain('\n', JsonSerializer.Serialize(new ElementEntry("a", "1"), ElementEntryContext.Default.ElementEntry));
		Assert.DoesNotContain('\n', JsonSerializer.Serialize(Optional.Some(1), OptionalJsonContext.Default.OptionalInt32));
	}

	[Theory]
	[InlineData("""[{"KEY":"a","Values":["1"]}]""")]
	[InlineData("""[{"key":"a","values":"1"}]""")]
	[InlineData("""[{"other":{"key":"x"},"key":"a","values":["1",2,null]}]""")]
	public void Entries_ReadInAnyCasingOrEscaping(string json)
	{
		ElementCollection collection = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection)!;

		Assert.Equal("1", Assert.Single(collection).Values.ToString());
		Assert.Equal("a", collection.Single().Key);
	}

	[Fact]
	public void ReadingFiveEntries_CostsTheEntriesAndTheCollection()
	{
		const string json = """[{"key":"x-a","values":["v"]},{"key":"x-b","values":["v"]},{"key":"x-c","values":["v"]},{"key":"x-d","values":["v"]},{"key":"x-e","values":["v","w"]}]""";

		Assert.InRange(LeastCost(() => _ = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection)), 1, 1000);
	}
}
