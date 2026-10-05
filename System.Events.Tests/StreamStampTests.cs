using System.Events.Domain;
using System.Events.DomainEvents;

namespace System.Events.Tests;

/// <summary>
/// An event raised by an aggregate is stamped with the stream's id, name and version in one copy, and not copied at all
/// when it already carries them.
/// </summary>
public sealed class StreamStampTests
{
	/// <summary>Counts the copies made of the events that share it.</summary>
	public sealed class Copies
	{
		public int Count { get; set; }
	}

	/// <summary>An event that counts the copies made of it.</summary>
	public sealed record Counted : DomainEvent
	{
		public Counted() { }

		[Diagnostics.CodeAnalysis.SetsRequiredMembers]
		private Counted(Counted original) : base(original)
		{
			Copies = original.Copies;
			Copies.Count++;
		}

		public Copies Copies { get; init; } = new();
	}

	public sealed class Ledger : Aggregate, IAggregateFactory<Ledger>
	{
		public Ledger() => On<Counted>(_ => { });

		public static Ledger Create(CreateArgs args) => new();

		public void Raise(IDomainEvent @event) => AppendEvent(@event);
	}

	/// <summary>A domain event that does not derive from <see cref="DomainEvent"/>: it gets the default stamp.</summary>
	public sealed record Plain : IDomainEvent
	{
		public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
		public Guid EventId { get; init; } = Guid.CreateVersion7();
		public string? CausationId { get; init; }
		public string? CorrelationId { get; init; }
		public Guid StreamId { get; init; }
		public string StreamName { get; init; } = string.Empty;
		public long StreamVersion { get; init; }
		public IReadOnlyDictionary<string, object?> Metadata { get; init; } = Collections.ObjectModel.ReadOnlyDictionary<string, object?>.Empty;

		public IDomainEvent WithStreamVersion(long streamVersion) => this with { StreamVersion = streamVersion };
		public IDomainEvent WithStreamId(Guid streamId) => this with { StreamId = streamId };
		public IDomainEvent WithStreamName(string streamName) => this with { StreamName = streamName };
		public IDomainEvent WithCausation(string causationId) => this with { CausationId = causationId };
		public IDomainEvent WithCorrelation(string correlationId) => this with { CorrelationId = correlationId };
		public IDomainEvent WithMetadata(string key, object? value) => this;
	}

	public sealed class PlainLedger : Aggregate, IAggregateFactory<PlainLedger>
	{
		public PlainLedger() => On<Plain>(_ => { });

		public static PlainLedger Create(CreateArgs args) => new();

		public void Raise(IDomainEvent @event) => AppendEvent(@event);
	}

	[Fact]
	public void WithStream_OfAnEventNotDerivedFromDomainEvent_SetsTheThreeValues()
	{
		var plain = new Plain { CausationId = "c" };

		IDomainEvent stamped = ((IDomainEvent)plain).WithStream(Guid.CreateVersion7(), "n", 4);

		Assert.Equal(("n", 4L, "c", plain.EventId), (stamped.StreamName, stamped.StreamVersion, stamped.CausationId, stamped.EventId));
		Assert.NotEqual(Guid.Empty, stamped.StreamId);

		var ledger = new PlainLedger();
		Guid id = Guid.CreateVersion7();
		ledger.Raise(new Plain { StreamId = id });
		IDomainEvent raised = Assert.Single(ledger.GetUncommittedEvents());
		Assert.Equal((id, nameof(PlainLedger), 0L), (raised.StreamId, raised.StreamName, raised.StreamVersion));
	}

	[Fact]
	public void RaisedEvent_IsStampedInOneCopy()
	{
		var ledger = new Ledger();
		Guid id = Guid.CreateVersion7();
		ledger.Raise(new Counted { StreamId = id });
		var second = new Counted { StreamId = Guid.Empty };

		ledger.Raise(second);

		Assert.Equal(1, second.Copies.Count);
		IDomainEvent[] raised = [.. ledger.GetUncommittedEvents()];
		Assert.Equal(2, raised.Length);
		Assert.Equal((id, nameof(Ledger), 1L), (raised[1].StreamId, raised[1].StreamName, raised[1].StreamVersion));
	}

	[Fact]
	public void StampedEvent_IsNotCopied()
	{
		var ledger = new Ledger();
		var stamped = new Counted { StreamId = Guid.CreateVersion7(), StreamName = nameof(Ledger), StreamVersion = 0 };

		ledger.Raise(stamped);

		Assert.Equal(0, stamped.Copies.Count);
		Assert.Same(stamped, Assert.Single(ledger.GetUncommittedEvents()));
	}

	[Fact]
	public void WithStream_CopiesOnce_AndKeepsTheEventValues()
	{
		var original = new Counted { StreamId = Guid.CreateVersion7(), StreamName = "a", StreamVersion = 1, CausationId = "c" };

		IDomainEvent stamped = ((IDomainEvent)original).WithStream(Guid.Empty, "b", 7);

		Assert.Equal(1, original.Copies.Count);
		Assert.Equal((Guid.Empty, "b", 7L, "c", original.EventId), (stamped.StreamId, stamped.StreamName, stamped.StreamVersion, stamped.CausationId, stamped.EventId));
	}
}
