using System.Events.Domain;
using System.Events.DomainEvents;

namespace System.Events.Tests;

public sealed class AggregateBehaviorTests
{
	[Fact]
	public void EventRaisedFromAHandler_GetsTheNextVersion_InCausalOrder()
	{
		var shop = new Cascade();
		Guid id = Guid.CreateVersion7();

		shop.Start(id);

		long[] versions = [.. shop.GetUncommittedEvents().Select(@event => @event.StreamVersion)];
		string[] kinds = [.. shop.GetUncommittedEvents().Select(@event => @event.GetType().Name)];
		Assert.Equal([0L, 1L], versions);
		Assert.Equal([nameof(CascadeStarted), nameof(CascadeFollowed)], kinds);
		Assert.Equal(1, shop.StreamVersion);
	}

	[Fact]
	public void HistoryOfAHandlerRaisedEvent_Replays()
	{
		var original = new Cascade();
		original.Start(Guid.CreateVersion7());
		IDomainEvent[] history = [.. original.GetUncommittedEvents()];

		// Replaying runs the handler again; the event it raised is already in the history, so its append is skipped.
		var replayed = new Cascade();
		replayed.LoadFromHistory(history);

		Assert.Equal(1, replayed.StreamVersion);
		Assert.Empty(replayed.GetUncommittedEvents());
	}

	[Fact]
	public void ExpectedStreamVersion_IsThePersistedVersion()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();
		counter.LoadFromHistory([new ProbeCounted { StreamId = id, StreamVersion = 0 }, new ProbeCounted { StreamId = id, StreamVersion = 1 }]);

		counter.Increment(id);

		Assert.Equal(2, counter.StreamVersion);
		Assert.Equal(1, counter.ExpectedStreamVersion);
		counter.MarkEventsAsCommitted();
		Assert.Equal(2, counter.ExpectedStreamVersion);
	}

	[Fact]
	public void AHandlerThatThrows_LeavesNoUncommittedEvent()
	{
		var failing = new Failing();

		Assert.Throws<InvalidOperationException>(() => failing.Break(Guid.CreateVersion7()));

		Assert.Empty(failing.GetUncommittedEvents());
		Assert.Equal(-1, failing.StreamVersion);
	}

	[Fact] // a throwing handler takes back the business version of its event and of the events it raised
	public void ThrowingHandler_AfterANestedEvent_RestoresTheBusinessVersion()
	{
		var aggregate = new SignificantFailing();
		Guid id = Guid.CreateVersion7();

		Assert.Throws<InvalidOperationException>(() => aggregate.AppendEvent(new CascadeStarted { StreamId = id }));

		Assert.Equal(1, aggregate.BusinessVersion);
		Assert.Empty(aggregate.GetUncommittedEvents());
	}

	private sealed class SignificantFailing : Aggregate
	{
		public SignificantFailing()
		{
			On<CascadeStarted>(@event =>
			{
				AppendEvent(new CascadeFollowed { StreamId = @event.StreamId });
				throw new InvalidOperationException("handler failed after raising an event");
			});
			On<CascadeFollowed>(_ => { });
		}

		protected override bool IsSignificantBusinessEvent(IDomainEvent @event) => true;
	}

	[Fact]
	public void AppendingAnEventOfAnotherStream_Throws()
	{
		var shop = new Cascade();
		shop.Start(Guid.CreateVersion7());

		Assert.Throws<ArgumentException>(() => shop.AppendEvent(new CascadeFollowed { StreamId = Guid.CreateVersion7() }));
	}

	[Fact]
	public void EventWithoutAHandler_ThrowsInvalidOperation()
	{
		var shop = new Cascade();
		var unhandled = new FailingEvent { StreamId = Guid.CreateVersion7() };

		Assert.Throws<InvalidOperationException>(() => shop.AppendEvent(unhandled));
		Assert.Throws<InvalidOperationException>(() => shop.LoadFromHistory([unhandled]));
	}

	[Fact]
	public void OutOfOrderHistory_ReplaysInVersionOrder_WithoutSortingTheCallersArray()
	{
		var original = new Cascade();
		original.Start(Guid.CreateVersion7());
		IDomainEvent[] reversed = [.. original.GetUncommittedEvents().Reverse()];

		var replayed = new Cascade();
		replayed.LoadFromHistory(reversed);

		Assert.Equal(1, replayed.StreamVersion);
		Assert.Equal(1L, reversed[0].StreamVersion);
	}

	[Fact]
	public void History_WithAVersionGap_ThrowsTheCorruptedException()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();

		EventStreamCorruptedException gap = Assert.Throws<EventStreamCorruptedException>(() =>
			counter.LoadFromHistory([new ProbeCounted { StreamId = id, StreamVersion = 0 }, new ProbeCounted { StreamId = id, StreamVersion = 2 }]));

		Assert.Equal((id, 1L, 2L), (gap.StreamId, gap.ExpectedVersion, gap.ActualVersion));
	}

	[Fact]
	public void History_NotStartingAtZero_ThrowsTheCorruptedException()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();

		EventStreamCorruptedException missing = Assert.Throws<EventStreamCorruptedException>(() =>
			counter.LoadFromHistory([new ProbeCounted { StreamId = id, StreamVersion = 3 }]));

		Assert.Equal((0L, 3L), (missing.ExpectedVersion, missing.ActualVersion));
	}

	[Fact]
	public void EventsWithoutMetadata_ShareOneEmptyDictionary() =>
		Assert.Same(new CascadeStarted { StreamId = Guid.Empty }.Metadata, new CascadeFollowed { StreamId = Guid.Empty }.Metadata);
}

public sealed record CascadeStarted : DomainEvent;

public sealed record CascadeFollowed : DomainEvent;

/// <summary>Raises a second event from the handler of the first, as AggregateStateContext hooks do.</summary>
public sealed class Cascade : Aggregate, IAggregateFactory<Cascade>
{
	public Cascade()
	{
		On<CascadeStarted>(@event => AppendEvent(new CascadeFollowed { StreamId = @event.StreamId }));
		On<CascadeFollowed>(_ => { });
	}

	public static Cascade Create(CreateArgs args) => new();

	public void Start(Guid id) => AppendEvent(new CascadeStarted { StreamId = id });
}

public sealed record FailingEvent : DomainEvent;

public sealed class Failing : Aggregate, IAggregateFactory<Failing>
{
	public Failing() => On<FailingEvent>(_ => throw new InvalidOperationException("handler failed"));

	public static Failing Create(CreateArgs args) => new();

	public void Break(Guid id) => AppendEvent(new FailingEvent { StreamId = id });
}
