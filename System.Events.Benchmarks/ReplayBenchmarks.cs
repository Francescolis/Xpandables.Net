using System.Events.Domain;
using System.Events.DomainEvents;

using BenchmarkDotNet.Attributes;

namespace System.Events.Benchmarks;

/// <summary>Replaying 1000 events into an aggregate.</summary>
[MemoryDiagnoser]
public class ReplayBenchmarks
{
	private IDomainEvent[] _history = [];

	[GlobalSetup]
	public void Setup()
	{
		Guid id = Guid.CreateVersion7();
		_history = [.. Enumerable.Range(0, 1000).Select(i => (IDomainEvent)new BenchCounted { StreamId = id, StreamVersion = i })];
	}

	[Benchmark]
	public int Replay()
	{
		var counter = new BenchCounter();
		counter.LoadFromHistory(_history);
		return counter.Count;
	}
}

public sealed record BenchCounted : DomainEvent;

public sealed class BenchCounter : Aggregate
{
	public BenchCounter() => On<BenchCounted>(_ => Count++);

	public int Count { get; private set; }
}
