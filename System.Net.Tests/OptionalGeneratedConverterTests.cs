using System.Optionals;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Net.Tests;

public readonly record struct Money(decimal Amount);

public sealed record Tag(string Name);

public sealed record MoneyOrder(Optional<Money> Total, Optional<Tag> Label);

[JsonSourceGenerationOptions(Converters = [typeof(OptionalJsonConverterFactory)])]
[JsonSerializable(typeof(MoneyOrder))]
internal sealed partial class GeneratedOptionalContext : JsonSerializerContext;

/// <summary>The Optional&lt;T&gt; generator registers the converters this project names (System.Net re-review).</summary>
public sealed class OptionalGeneratedConverterTests
{
	[Fact]
	public void Order_RoundTrips()
	{
		var order = new MoneyOrder(Optional.Some(new Money(12.5m)), Optional.Empty<Tag>());

		string json = JsonSerializer.Serialize(order, GeneratedOptionalContext.Default.MoneyOrder);
		MoneyOrder read = JsonSerializer.Deserialize(json, GeneratedOptionalContext.Default.MoneyOrder)!;

		Assert.Equal("""{"Total":{"Amount":12.5},"Label":null}""", json);
		Assert.Equal(12.5m, read.Total.Value.Amount);
		Assert.True(read.Label.IsEmpty);
	}
}
