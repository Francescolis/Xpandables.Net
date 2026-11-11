/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/

namespace System.States;

/// <summary>
/// Represents the context for managing state transitions with thread-safety.
/// </summary>
/// <remarks>
/// No lock is held while user code runs: <see cref="CanTransitionTo"/>, the virtual callbacks, the events and
/// the states' enter/exit methods all run on the calling thread outside any lock, so a handler may block on
/// work that reads <see cref="CurrentState"/> or transitions this context from another thread. The state is
/// replaced with an atomic compare-and-swap against the state the transition started from, before any state exits: a
/// transition whose swap finds the state already replaced throws <see cref="InvalidOperationException"/>, having run
/// only its pre-swap callbacks (<see cref="CanTransitionTo"/>, <see cref="OnStateTransitioning"/>,
/// <see cref="StateTransitioning"/>); the previous state's <see cref="IState.ExitStateContext"/> runs for the winner
/// only. Another thread can observe the new state before the previous state's exit and the new state's enter have
/// completed. A transition refused by <see cref="CanTransitionTo"/> runs none of the others and raises no event. An
/// exception thrown by the previous state's exit or by the new state's enter leaves the new state current; the
/// post-transition callback and event do not run.
/// <para>The swap compares references, so it does not detect a state that was replaced and then restored in the
/// meantime (A to B to A, with the same A instance): the transition then applies over the restored state, its
/// callbacks having seen the state before the round trip.</para>
/// </remarks>
/// <typeparam name="TState">The type of the state.</typeparam>
public abstract class StateContext<TState> : IStateContext<TState>
	where TState : class, IState
{
	private readonly IStateContext _context;
	private volatile TState? _currentState;

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioning;

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioned;

	/// <summary>
	/// Gets the current state. The read is lock-free (the backing field is volatile).
	/// </summary>
	public TState CurrentState => _currentState!;

	/// <summary>
	/// Initializes a new instance of the <see cref="StateContext{TState}"/>
	/// class with the specified initial state.
	/// </summary>
	/// <param name="initialState">The initial state.</param>
	/// <remarks>The initial state is not a transition: no hook runs and no event is raised (a derived class is not
	/// constructed yet); the state only enters its context.</remarks>
	/// <exception cref="ArgumentNullException">Thrown when the initial state is null.</exception>
	protected StateContext(TState initialState)
	{
		ArgumentNullException.ThrowIfNull(initialState);
		_context = this;
		_currentState = initialState;
		initialState.EnterStateContext(this);
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="StateContext{TState}"/> class that manages the state of another
	/// context, the one its states enter and exit and its events come from.
	/// </summary>
	/// <param name="initialState">The initial state.</param>
	/// <param name="context">The context this one works for: a type that cannot derive from
	/// <see cref="StateContext{TState}"/> (it has another base class) holds one and forwards to it.</param>
	/// <remarks>The initial state is not a transition: no hook runs and no event is raised; the state only enters
	/// <paramref name="context"/>.</remarks>
	/// <exception cref="ArgumentNullException">Thrown when the initial state or the context is null.</exception>
	protected StateContext(TState initialState, IStateContext context)
	{
		ArgumentNullException.ThrowIfNull(initialState);
		ArgumentNullException.ThrowIfNull(context);
		_context = context;
		_currentState = initialState;
		initialState.EnterStateContext(context);
	}

	/// <summary>
	/// Transitions to the specified state with thread-safety and validation.
	/// </summary>
	/// <remarks>Order: <see cref="CanTransitionTo"/>, <see cref="OnStateTransitioning"/>,
	/// <see cref="StateTransitioning"/>, the swap, exit of the previous state, enter of the new state,
	/// <see cref="OnStateTransitioned"/>, <see cref="StateTransitioned"/>. An exception thrown before the swap
	/// leaves the current state unchanged; one thrown by the previous state's exit leaves the new state current, not
	/// entered; one thrown by the new state's enter leaves it current. After either, the post-transition callback and
	/// event do not run.</remarks>
	/// <param name="state">The state to transition to.</param>
	/// <exception cref="ArgumentNullException">Thrown when the state is null.</exception>
	/// <exception cref="InvalidOperationException">Thrown when transition is not allowed, or when the current
	/// state no longer matches the state this transition started from (a concurrent transition, including one
	/// re-entrantly triggered by this transition's own <see cref="OnStateTransitioning"/> or
	/// <see cref="StateTransitioning"/>, already replaced it). This transition's own pre-swap callbacks may
	/// already have run; no state has exited.</exception>
	public void TransitionToState(TState state)
	{
		ArgumentNullException.ThrowIfNull(state);

		TState? previousState = _currentState;

		if (!CanTransitionTo(state))
		{
			throw new InvalidOperationException(
				$"Invalid state transition from {previousState?.GetType().Name ?? "null"} to {state.GetType().Name}");
		}

		// Built (and the clock read) when the transition starts, for the events' subscribers only, once for both events; a
		// subscriber added during the transition gets them when its event is raised.
		StateTransitionEventArgs? transitionArgs = StateTransitioning is null && StateTransitioned is null
			? null
			: TransitionArgs(previousState, state);

		OnStateTransitioning(previousState, state);
		if (StateTransitioning is { } transitioning)
		{
			transitioning.Invoke(_context, transitionArgs ??= TransitionArgs(previousState, state));
		}

		// Decided before any state exits: a transition that lost the race to a concurrent one exits nothing.
		TState? replaced = Interlocked.CompareExchange(ref _currentState, state, previousState);
		if (!ReferenceEquals(replaced, previousState))
		{
			throw CreateConcurrentTransitionException(previousState, state, replaced);
		}

		previousState?.ExitStateContext(_context);
		state.EnterStateContext(_context);

		OnStateTransitioned(previousState, state);
		if (StateTransitioned is { } transitioned)
		{
			transitioned.Invoke(_context, transitionArgs ?? TransitionArgs(previousState, state));
		}
	}

	private StateTransitionEventArgs TransitionArgs(TState? previousState, TState state) => new()
	{
		PreviousState = previousState,
		NewState = state,
		TransitionTime = TimeProvider.GetUtcNow()
	};

	/// <summary>
	/// The clock of <see cref="StateTransitionEventArgs.TransitionTime"/>: <see cref="TimeProvider.System"/> unless a
	/// derived context overrides it with the application's <see cref="System.TimeProvider"/> (or a fake one in a test).
	/// </summary>
	/// <remarks>The time is read when the transition starts, before the swap: both events of a transition carry it.</remarks>
	protected virtual TimeProvider TimeProvider => TimeProvider.System;

	private static InvalidOperationException CreateConcurrentTransitionException(
		TState? previousState, TState state, TState? actualState) =>
		new(
			$"State transition from {previousState?.GetType().Name ?? "null"} to {state.GetType().Name} was not applied: " +
			$"a concurrent transition changed the state to {actualState?.GetType().Name ?? "null"}.");

	/// <summary>
	/// Determines if transition to the specified state is allowed.
	/// Override to implement custom transition validation logic.
	/// </summary>
	/// <param name="newState">The target state.</param>
	/// <returns>True if transition is allowed, false otherwise.</returns>
	protected virtual bool CanTransitionTo(TState newState) => true;

	/// <summary>
	/// Called before state transition. Override to implement pre-transition logic.
	/// </summary>
	/// <param name="currentState">The current state.</param>
	/// <param name="newState">The new state.</param>
	protected virtual void OnStateTransitioning(TState? currentState, TState newState) { }

	/// <summary>
	/// Called after successful state transition. Override to implement post-transition logic.
	/// </summary>
	/// <param name="previousState">The previous state.</param>
	/// <param name="currentState">The current state.</param>
	protected virtual void OnStateTransitioned(TState? previousState, TState currentState) { }
}
