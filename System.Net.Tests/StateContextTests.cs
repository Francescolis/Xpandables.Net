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

		public Action? OnExit { get; set; }

		public Action? OnEnter { get; set; }

		protected override void OnEnteringStateContext(TestContext context)
		{
			context.Write($"Enter {Name}");
			OnEnter?.Invoke();
		}

		protected override void OnExitingStateContext(TestContext context)
		{
			context.Write($"Exit {Name}");
			OnExit?.Invoke();
		}
	}

	private sealed class TestContext : StateContext<TestState>
	{
		public TestContext(TestState initialState) : base(initialState) { }

		public List<string> Log { get; } = [];

		public Func<TestState, bool>? Allow { get; init; }

		public TimeProvider? Clock { get; init; }

		protected override TimeProvider TimeProvider => Clock ?? base.TimeProvider;

		// Two transitions may log at once (ConcurrentTransitions_TheLoserExitsNothing).
		public void Write(string entry)
		{
			lock (Log)
			{
				Log.Add(entry);
			}
		}

		protected override bool CanTransitionTo(TestState newState) => Allow?.Invoke(newState) ?? true;

		protected override void OnStateTransitioning(TestState? currentState, TestState newState) =>
			Write($"OnTransitioning {currentState?.Name}->{newState.Name} current={CurrentState?.Name}");

		protected override void OnStateTransitioned(TestState? previousState, TestState currentState) =>
			Write($"OnTransitioned {previousState?.Name}->{currentState.Name} current={CurrentState.Name}");
	}

	private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	[Fact] // defect: a transition that lost the race had already exited the previous state
	public void ConcurrentTransitions_TheLoserExitsNothing()
	{
		var a = new TestState("A");
		var context = new TestContext(a);
		using var started = new Barrier(2);
		using var exiting = new Barrier(2);
		int exits = 0;
		// Both transitions start from A; a loser that exits A would meet the winner at the exit.
		context.StateTransitioning += (_, _) => { _ = started.SignalAndWait(TimeSpan.FromSeconds(5)); };
		a.OnExit = () =>
		{
			_ = Interlocked.Increment(ref exits);
			_ = exiting.SignalAndWait(TimeSpan.FromMilliseconds(200));
		};
		Exception?[] failures = new Exception?[2];
		TestState[] targets = [new TestState("B"), new TestState("C")];

		Thread[] threads = [.. targets.Select((target, index) => new Thread(() =>
			failures[index] = Record.Exception(() => context.TransitionToState(target))))];
		Array.ForEach(threads, static thread => thread.Start());
		Array.ForEach(threads, static thread => thread.Join());

		Assert.Equal(1, exits);
		Assert.Single(failures, static failure => failure is InvalidOperationException);
		Assert.Single(failures, static failure => failure is null);
	}

	[Fact]
	public void ExitThrows_TheNewStateIsCurrentNotEntered_NoPostTransitionCallbackOrEvent()
	{
		var a = new TestState("A") { OnExit = () => throw new TimeoutException("exit") };
		var b = new TestState("B");
		var context = new TestContext(a);
		bool transitioned = false;
		context.StateTransitioned += (_, _) => transitioned = true;
		context.Log.Clear();

		var failure = Assert.Throws<TimeoutException>(() => context.TransitionToState(b));

		Assert.Equal("exit", failure.Message);
		Assert.Same(b, context.CurrentState);
		Assert.DoesNotContain("Enter B", context.Log);
		Assert.DoesNotContain(context.Log, static entry => entry.StartsWith("OnTransitioned", StringComparison.Ordinal));
		Assert.False(transitioned);
	}

	[Fact]
	public void EnterThrows_TheNewStateIsCurrent_NoPostTransitionCallbackOrEvent()
	{
		var a = new TestState("A");
		var b = new TestState("B") { OnEnter = () => throw new TimeoutException("enter") };
		var context = new TestContext(a);
		bool transitioned = false;
		context.StateTransitioned += (_, _) => transitioned = true;
		context.Log.Clear();

		var failure = Assert.Throws<TimeoutException>(() => context.TransitionToState(b));

		Assert.Equal("enter", failure.Message);
		Assert.Same(b, context.CurrentState);
		Assert.Contains("Exit A", context.Log);
		Assert.DoesNotContain(context.Log, static entry => entry.StartsWith("OnTransitioned", StringComparison.Ordinal));
		Assert.False(transitioned);
	}

	[Fact] // the transition time comes from the context's clock, never DateTimeOffset.UtcNow
	public void TransitionTime_ComesFromTheContextsTimeProvider()
	{
		DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
		var context = new TestContext(new TestState("A")) { Clock = new FixedTimeProvider(now) };
		DateTimeOffset? seen = null;
		context.StateTransitioned += (_, e) => seen = e.TransitionTime;

		context.TransitionToState(new TestState("B"));

		Assert.Equal(now, seen);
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
