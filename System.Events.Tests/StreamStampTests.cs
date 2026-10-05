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

	[Fact]
	public void A_raised_event_is_stamped_in_one_copy()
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
	public void An_event_already_stamped_is_not_copied()
	{
		var ledger = new Ledger();
		var stamped = new Counted { StreamId = Guid.CreateVersion7(), StreamName = nameof(Ledger), StreamVersion = 0 };

		ledger.Raise(stamped);

		Assert.Equal(0, stamped.Copies.Count);
		Assert.Same(stamped, Assert.Single(ledger.GetUncommittedEvents()));
	}

	[Fact]
	public void A_stamp_through_the_interface_keeps_the_event_values()
	{
		var original = new Counted { StreamId = Guid.CreateVersion7(), StreamName = "a", StreamVersion = 1, CausationId = "c" };

		IDomainEvent stamped = ((IDomainEvent)original).WithStream(Guid.Empty, "b", 7);

		Assert.Equal(1, original.Copies.Count);
		Assert.Equal((Guid.Empty, "b", 7L, "c", original.EventId), (stamped.StreamId, stamped.StreamName, stamped.StreamVersion, stamped.CausationId, stamped.EventId));
	}
}
