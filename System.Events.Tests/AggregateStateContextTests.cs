using System.Events.Domain;
using System.States;

namespace System.Events.Tests;

/// <summary>The state context sets its initial state quietly and runs its hooks and events outside its lock.</summary>
public sealed class AggregateStateContextTests
{
	[Fact]
	public void Construction_CallsNoVirtualHookAndRaisesNoEvent() =>
		Assert.Empty(new ProbeContext().Calls);

	[Fact]
	public void InitialState_IsNotATransition() =>
		Assert.IsType<Draft>(new RejectingContext().CurrentState);

	[Fact]
	public void TransitionHandlers_RunOutsideTheLock()
	{
		var context = new ProbeContext();
		bool readFromAnotherThread = false;
		context.StateTransitioned += (_, _) =>
			readFromAnotherThread = Task.Run(() => context.CurrentState).Wait(TimeSpan.FromSeconds(2));

		context.TransitionToState(new Submitted());

		Assert.True(readFromAnotherThread);
	}

	[Fact]
	public void ThrowingPreTransitionHandler_LeavesTheStateUnchanged()
	{
		var context = new ProbeContext();
		context.StateTransitioning += (_, _) => throw new InvalidOperationException("vetoed");

		Assert.Throws<InvalidOperationException>(() => context.TransitionToState(new Submitted()));

		Assert.IsType<Draft>(context.CurrentState);
	}

	[Fact]
	public void Transition_StatesEnterTheAggregate_EventsComeFromIt()
	{
		var context = new ProbeContext();
		List<object?> senders = [];
		context.StateTransitioning += (sender, _) => senders.Add(sender);
		context.StateTransitioned += (sender, _) => senders.Add(sender);

		context.TransitionToState(new Submitted());

		Assert.Equal([context, context], senders);
		Assert.Same(context, ((Submitted)context.CurrentState).EnteredBy);
	}

	public abstract class ProbeState : State<ProbeContextBase>;

	public sealed class Draft : ProbeState;

	public sealed class Submitted : ProbeState
	{
		public ProbeContextBase? EnteredBy { get; private set; }

		protected override void OnEnteringStateContext(ProbeContextBase context) => EnteredBy = context;
	}

	public abstract class ProbeContextBase() : AggregateStateContext<ProbeState>(new Draft());

	public sealed class ProbeContext : ProbeContextBase
	{
		// Initializers run before the base constructor: a hook called from there is recorded.
		public List<string> Calls { get; } = [];

		protected override bool CanTransitionTo(ProbeState newState)
		{
			Calls.Add(nameof(CanTransitionTo));
			return true;
		}

		protected override void OnStateTransitioning(ProbeState? currentState, ProbeState newState) =>
			Calls.Add(nameof(OnStateTransitioning));
	}

	public sealed class RejectingContext : ProbeContextBase
	{
		protected override bool CanTransitionTo(ProbeState newState) => false;
	}
}
