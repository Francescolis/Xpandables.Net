using System.Events.DomainEvents;
using System.Events.Tests.Support;
using System.States;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>A snapshot stores its memento by the memento's own type, and the stream version it was taken at.</summary>
public sealed class SnapshotTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Snapshot_RoundTrips_TheMementoByItsOwnType()
	{
		await using ServiceProvider provider = _database.CreateProvider(
			types: new Dictionary<string, Type> { ["Tests.CounterMemento"] = typeof(CounterMemento) },
			json: SnapshotJsonContext.Default);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();

		await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 49, Memento = new CounterMemento(7) });
		EnvelopeResult? envelope = await store.GetLatestSnapshotAsync(id);

		Assert.NotNull(envelope);
		ISnapshotEvent snapshot = Assert.IsAssignableFrom<ISnapshotEvent>(envelope.Value.Event);
		Assert.Equal(new CounterMemento(7), snapshot.Memento);
		Assert.Equal(49, snapshot.StreamVersion);
		Assert.Equal(id, snapshot.OwnerId);
		Assert.Equal(49, envelope.Value.StreamVersion);
		Assert.Equal("Tests.CounterMemento", envelope.Value.EventName);
	}

	[Fact]
	public async Task Snapshot_WithoutCacheTypeAttribute_UsesTheTypeName()
	{
		Guid id = Guid.CreateVersion7();
		await using (ServiceProvider writer = _database.CreateProvider(
			types: new Dictionary<string, Type> { [nameof(PlainMemento)] = typeof(PlainMemento) },
			json: SnapshotJsonContext.Default))
		{
			await using AsyncServiceScope scope = writer.CreateAsyncScope();
			IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
			await store.AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 3, Memento = new PlainMemento("x") });

			EnvelopeResult? envelope = await store.GetLatestSnapshotAsync(id);
			Assert.Equal(new PlainMemento("x"), ((ISnapshotEvent)envelope!.Value.Event).Memento);
			Assert.Equal(nameof(PlainMemento), envelope.Value.EventName);
		}

		await using ServiceProvider reader = _database.CreateProvider(json: SnapshotJsonContext.Default);
		await using AsyncServiceScope readerScope = reader.CreateAsyncScope();
		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			readerScope.ServiceProvider.GetRequiredService<IEventStore>().GetLatestSnapshotAsync(id));
		Assert.Contains(nameof(PlainMemento), exception.Message, StringComparison.Ordinal);
	}
}

[CacheType("Tests.CounterMemento")]
public sealed record CounterMemento(int Count) : IMemento;

public sealed record PlainMemento(string Text) : IMemento;

[JsonSerializable(typeof(SqliteDeposited))]
[JsonSerializable(typeof(SqliteShipped))]
[JsonSerializable(typeof(CounterMemento))]
[JsonSerializable(typeof(PlainMemento))]
internal sealed partial class SnapshotJsonContext : JsonSerializerContext;
