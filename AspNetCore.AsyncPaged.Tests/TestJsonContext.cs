using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>The JSON metadata the pagination tests share: reflection-based, which tests (unlike libraries) may use.</summary>
internal sealed class TestJsonContext : IJsonSerializerContext
{
	public JsonSerializerOptions SerializerOptions { get; } = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

	public JsonTypeInfo ResolveJsonTypeInfo(Type type) => SerializerOptions.GetTypeInfo(type);
}
