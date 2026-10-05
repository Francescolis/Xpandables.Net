using System.Net;
using System.Results;
using System.Text.Json.Serialization;

namespace System.Net.Benchmarks;

public sealed record User(int Id, string Name, string Email);

/// <summary>The minimal native outcome: a value and a status.</summary>
public sealed record NativeResult<T>(T? Value, HttpStatusCode Status);

/// <summary>The minimal native failure: what problem details carry.</summary>
public sealed class NativeProblem
{
	public string? Title { get; set; }

	public string? Detail { get; set; }

	public int Status { get; set; }

	public Dictionary<string, string[]>? Errors { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(NativeResult<User>))]
[JsonSerializable(typeof(NativeProblem))]
[JsonSerializable(typeof(Result<User>))]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
public sealed partial class BenchJsonContext : JsonSerializerContext;

internal static class Data
{
	internal static readonly User Jane = new(42, "Jane", "jane@example.com");

	internal const string ProblemJson =
		"""{"type":"https://httpstatuses.io/409","title":"Conflict","status":409,"detail":"The name is taken.","errors":{"name":["taken"],"email":["invalid"]}}""";
}
