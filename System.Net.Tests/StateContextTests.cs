using System.States;

namespace System.Net.Tests;

public sealed class StateContextTests
{
	[Fact]
	public void TransitionToState_SingleThread_PreservesCallbackOrder()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var context = new TestContext(a);
		context.StateTransitioning += (_, _) => context.Log.Add($"Transitioning current={context.CurrentState.Name}");
		context.StateTransitioned += (_, _) => context.Log.Add($"Transitioned current={context.CurrentState.Name}");
		context.Log.Clear();

		context.TransitionToState(b);

		Assert.Equal(
			[
				"OnTransitioning A->B current=A",
				"Transitioning current=A",
				"Exit A",
				"Enter B",
				"OnTransitioned A->B current=B",
				"Transitioned current=B",
			],
			context.Log);
		Assert.Same(b, context.CurrentState);
	}

	[Fact]
	public async Task TransitionedHandler_WaitingOnTransitionFromAnotherThread_DoesNotDeadlock()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var c = new TestState("C");
		var context = new TestContext(a);
		context.StateTransitioned += (_, e) =>
		{
			if (ReferenceEquals(e.NewState, b))
			{
				// Blocks the transitioning thread until another thread has completed its own transition.
				// The 10 s bound only releases the threads of a failed run; the test fails after 5 s.
#pragma warning disable xUnit1031 // Do not use blocking task operations in test method
				_ = Task.Run(() => context.TransitionToState(c)).Wait(TimeSpan.FromSeconds(10));
#pragma warning restore xUnit1031
			}
		};

		Task work = Task.Run(() => context.TransitionToState(b));
		Task winner = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(5)));

		Assert.Same(work, winner);
		await work;
		Assert.Same(c, context.CurrentState);
	}

	[Fact]
	public void TransitionToState_StateChangedByTransitioningHandler_Throws()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var c = new TestState("C");
		var context = new TestContext(a);
		context.StateTransitioning += (_, e) =>
		{
			if (ReferenceEquals(e.NewState, b))
			{
				context.TransitionToState(c);
			}
		};

		Assert.Throws<InvalidOperationException>(() => context.TransitionToState(b));
		Assert.Same(c, context.CurrentState);
		Assert.Equal(1, context.Log.Count(entry => entry == "Exit A"));
		Assert.DoesNotContain("Enter B", context.Log);
		Assert.DoesNotContain(context.Log, entry => entry.StartsWith("OnTransitioned A->B", StringComparison.Ordinal));
	}

	[Fact] // deferred minor N3: a refused transition runs no callback, raises no event and changes nothing
	public void TransitionToState_Refused_RunsNothing()
	{
		var a = new TestState("A");
		var b = new TestState("B");
		var context = new TestContext(a) { Allow = state => !ReferenceEquals(state, b) };
		bool raised = false;
		context.StateTransitioning += (_, _) => raised = true;
		context.StateTransitioned += (_, _) => raised = true;
		context.Log.Clear();

		Assert.Throws<InvalidOperationException>(() => context.TransitionToState(b));

		Assert.Empty(context.Log);
		Assert.False(raised);
		Assert.Same(a, context.CurrentState);
	}

	private sealed class TestState(string name) : State<TestContext>
	{
		public string Name { get; } = name;

		protected override void OnEnteringStateContext(TestContext context) => context.Log.Add($"Enter {Name}");

		protected override void OnExitingStateContext(TestContext context) => context.Log.Add($"Exit {Name}");
	}

	private sealed class TestContext : StateContext<TestState>
	{
		public TestContext(TestState initialState) : base(initialState) { }

		public List<string> Log { get; } = [];

		public Func<TestState, bool>? Allow { get; init; }

		protected override bool CanTransitionTo(TestState newState) => Allow?.Invoke(newState) ?? true;

		protected override void OnStateTransitioning(TestState? currentState, TestState newState) =>
			Log.Add($"OnTransitioning {currentState?.Name}->{newState.Name} current={CurrentState?.Name}");

		protected override void OnStateTransitioned(TestState? previousState, TestState currentState) =>
			Log.Add($"OnTransitioned {previousState?.Name}->{currentState.Name} current={CurrentState.Name}");
	}

	[Fact]
	public void Constructor_EntersTheInitialState_WithoutTransitionHooksOrEvents()
	{
		var a = new TestState("A");

		var context = new TestContext(a);

		Assert.Equal(["Enter A"], context.Log);
		Assert.Same(a, context.CurrentState);
	}
}
