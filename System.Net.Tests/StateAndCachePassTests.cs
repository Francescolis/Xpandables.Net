using System.States;

namespace System.Net.Tests;

/// <summary>
/// A transition builds its event arguments (and reads the clock) only for subscribers; the memory-aware cache updates an
/// entry without a closure.
/// </summary>
public sealed class StateAndCachePassTests
{
	[Fact]
	public void Transition_GivesItsSubscribersBothStatesAndTheTime()
	{
		var off = new Off();
		var on = new On();
		var machine = new Machine(off);
		List<string> seen = [];
		machine.StateTransitioning += (_, args) => seen.Add($"ing {args.PreviousState?.GetType().Name}->{args.NewState.GetType().Name} {args.TransitionTime != default}");
		machine.StateTransitioned += (_, args) => seen.Add($"ed {args.PreviousState?.GetType().Name}->{args.NewState.GetType().Name} {args.TransitionTime != default}");

		machine.TransitionToState(on);

		Assert.Same(on, machine.CurrentState);
		Assert.Equal(["ing Off->On True", "ed Off->On True"], seen);
	}

	[Fact]
	public void TransitionTime_IsTheStart_TheSameForBothEvents()
	{
		var machine = new Machine(new Off());
		List<DateTimeOffset> times = [];
		var slow = new Slow();
		machine.StateTransitioned += (_, args) => times.Add(args.TransitionTime);
		machine.TransitionToState(slow);
		machine.StateTransitioning += (_, args) => times.Add(args.TransitionTime);
		machine.TransitionToState(new Off());

		Assert.True(times[0] < slow.EnteredAt, "the time is read before the state is entered");
		Assert.Equal(times[1], times[2]);
	}

	[Fact]
	public void Transition_WithoutSubscribers_Changes_TheState()
	{
		var off = new Off();
		var on = new On();
		var machine = new Machine(off);

		machine.TransitionToState(on);
		machine.TransitionToState(off);

		Assert.Same(off, machine.CurrentState);
		Assert.Equal(1, on.Entered);
	}

	[Fact]
	public void CacheUpdate_AllocatesItsWeakReferenceAndNode_NoClosure()
	{
		using var cache = new MemoryAwareCache<string, object>();
		object value = new();
		cache.AddOrUpdate("k", value);
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			cache.AddOrUpdate("k", value);
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		// The weak reference (24 bytes) and the dictionary's node, which ConcurrentDictionary replaces for a value it
		// cannot write atomically (the entry: a reference and a time).
		Assert.InRange(least, 1, 80);
		Assert.True(cache.TryGetValue("k", out object? stored));
		Assert.Same(value, stored);
	}

	[Fact]
	public void ContextWithAnOwner_StatesEnterAndExitTheOwner_EventsComeFromIt()
	{
		var owner = new Owner();
		List<object?> senders = [];
		owner.StateTransitioning += (sender, _) => senders.Add(sender);
		owner.StateTransitioned += (sender, _) => senders.Add(sender);

		owner.TransitionToState(new OwnedB());

		Assert.Equal(["enter A", "exit A", "enter B"], owner.Visits);
		Assert.All(senders, sender => Assert.Same(owner, sender));
		Assert.Equal(2, senders.Count);
	}

	public sealed class Owner : IStateContext<OwnedState>
	{
		private readonly Inner _inner;

		public Owner() => _inner = new Inner(new OwnedA(), this);

		public List<string> Visits { get; } = [];

		public OwnedState CurrentState => _inner.CurrentState;

		public event EventHandler<StateTransitionEventArgs>? StateTransitioning
		{
			add => _inner.StateTransitioning += value;
			remove => _inner.StateTransitioning -= value;
		}

		public event EventHandler<StateTransitionEventArgs>? StateTransitioned
		{
			add => _inner.StateTransitioned += value;
			remove => _inner.StateTransitioned -= value;
		}

		public void TransitionToState(OwnedState state) => _inner.TransitionToState(state);

		private sealed class Inner(OwnedState initialState, Owner owner) : StateContext<OwnedState>(initialState, owner);
	}

	public abstract class OwnedState : State<Owner>
	{
		protected override void OnEnteringStateContext(Owner context) => context.Visits.Add($"enter {GetType().Name[^1]}");

		protected override void OnExitingStateContext(Owner context) => context.Visits.Add($"exit {GetType().Name[^1]}");
	}

	public sealed class OwnedA : OwnedState;

	public sealed class OwnedB : OwnedState;

	public sealed class Machine(MachineState initial) : StateContext<MachineState>(initial);

	public abstract class MachineState : State<Machine>;

	public sealed class On : MachineState
	{
		public int Entered { get; private set; }

		protected override void OnEnteringStateContext(Machine context) => Entered++;
	}

	public sealed class Off : MachineState;

	public sealed class Slow : MachineState
	{
		public DateTimeOffset EnteredAt { get; private set; }

		protected override void OnEnteringStateContext(Machine context)
		{
			Thread.Sleep(20);
			EnteredAt = DateTimeOffset.UtcNow;
		}
	}
}
