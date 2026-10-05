using System.Collections;
using System.Net.Http.Headers;
using System.Results;
using System.Text.Json;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using Microsoft.Extensions.Primitives;

namespace System.Net.Benchmarks;

/// <summary>
/// <see cref="ElementCollection"/> against <c>Dictionary&lt;string, StringValues&gt;</c> (case-insensitive keys): building
/// five entries, a lookup, an enumeration, the copy of response headers, and the JSON of five entries.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class CollectionBenchmarks
{
	private static readonly string[] Keys = ["x-a", "x-b", "x-c", "x-d", "x-e"];

	private readonly Dictionary<string, StringValues> _dictionary = Native();
	private readonly ElementCollection _collection = Library();
	private readonly Dictionary<string, string[]> _jsonDictionary = Keys.ToDictionary(static key => key, static key => new[] { "value" });
	private HttpResponseMessage _response = null!;

	[GlobalSetup]
	public void Setup()
	{
		_response = new HttpResponseMessage();
		foreach (string key in Keys)
		{
			_response.Headers.TryAddWithoutValidation(key, "value");
		}

		_response.Headers.TryAddWithoutValidation("x-many", ["1", "2"]);
		Console.WriteLine($"// JSON, native:  {JsonSerializer.Serialize(_jsonDictionary, BenchJsonContext.Default.DictionaryStringStringArray)}");
		Console.WriteLine($"// JSON, library: {JsonSerializer.Serialize(_collection, ResultJsonContext.Default.ElementCollection)}");
	}

	[GlobalCleanup]
	public void Cleanup() => _response.Dispose();

	private static Dictionary<string, StringValues> Native()
	{
		Dictionary<string, StringValues> dictionary = new(StringComparer.OrdinalIgnoreCase);
		foreach (string key in Keys)
		{
			dictionary[key] = "value";
		}

		return dictionary;
	}

	private static ElementCollection Library()
	{
		ElementCollection collection = [];
		foreach (string key in Keys)
		{
			collection.Add(key, "value");
		}

		return collection;
	}

	[BenchmarkCategory("Build"), Benchmark(Baseline = true)]
	public Dictionary<string, StringValues> NativeBuild() => Native();

	[BenchmarkCategory("Build"), Benchmark]
	public ElementCollection LibraryBuild() => Library();

	[BenchmarkCategory("Lookup"), Benchmark(Baseline = true)]
	public bool NativeLookup() => _dictionary.TryGetValue("X-C", out StringValues _);

	[BenchmarkCategory("Lookup"), Benchmark]
	public bool LibraryLookup() => _collection.TryGetEntry("X-C", out ElementEntry? _);

	[BenchmarkCategory("Enumerate"), Benchmark(Baseline = true)]
	public int NativeEnumerate()
	{
		int length = 0;
		foreach (KeyValuePair<string, StringValues> pair in _dictionary)
		{
			length += pair.Value.Count;
		}

		return length;
	}

	[BenchmarkCategory("Enumerate"), Benchmark]
	public int LibraryEnumerate()
	{
		int length = 0;
		foreach (ElementEntry entry in _collection)
		{
			length += entry.Values.Count;
		}

		return length;
	}

	[BenchmarkCategory("FromHeaders"), Benchmark(Baseline = true)]
	public Dictionary<string, StringValues> NativeFromHeaders()
	{
		Dictionary<string, StringValues> headers = new(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, HeaderStringValues> header in _response.Headers.NonValidated)
		{
			headers[header.Key] = header.Value.Count == 1 ? new StringValues(header.Value.ToString()) : new StringValues([.. header.Value]);
		}

		return headers;
	}

	[BenchmarkCategory("FromHeaders"), Benchmark]
	public ElementCollection LibraryFromHeaders() => _response.Headers.ToElementCollection();

	[BenchmarkCategory("Json"), Benchmark(Baseline = true)]
	public string NativeJson() => JsonSerializer.Serialize(_jsonDictionary, BenchJsonContext.Default.DictionaryStringStringArray);

	[BenchmarkCategory("Json"), Benchmark]
	public string LibraryJson() => JsonSerializer.Serialize(_collection, ResultJsonContext.Default.ElementCollection);
}
