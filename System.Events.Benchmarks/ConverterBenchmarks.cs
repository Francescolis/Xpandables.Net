using System.Events.Data;
using System.Events.DomainEvents;
using System.Text.Json;
using System.Text.Json.Serialization;

using BenchmarkDotNet.Attributes;

namespace System.Events.Benchmarks;

/// <summary>A domain event written to and read back from its entity.</summary>
[MemoryDiagnoser]
public class ConverterBenchmarks
{
	private readonly EventConverterDomain _converter = new(new EventSerializer(
		new EventTypeRegistry([new EventTypeInfo(typeof(BenchDeposited), nameof(BenchDeposited), 1, [])]),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = BenchJsonContext.Default }),
		[]));
	private readonly BenchDeposited _event = new() { StreamId = Guid.CreateVersion7(), Amount = 12.5m };

	[Benchmark]
	public IDomainEvent RoundTrip() => _converter.ConvertDataToEvent(_converter.ConvertEventToData(_event));
}

public sealed record BenchDeposited : DomainEvent
{
	public required decimal Amount { get; init; }
}

[JsonSerializable(typeof(BenchDeposited))]
internal sealed partial class BenchJsonContext : JsonSerializerContext;
