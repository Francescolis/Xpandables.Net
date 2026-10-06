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
using System.States;

namespace System.Events.Domain;

/// <summary>
/// Provides a base class for aggregates that manage their state using a state machine pattern. Enables controlled
/// transitions between states and exposes events for state changes.
/// </summary>
/// <remarks>The transitions are those of <see cref="StateContext{TState}"/>, which this aggregate holds (it derives
/// from <see cref="Aggregate"/>): the same order, thread-safety and events, the states entering and exiting this
/// aggregate and the events coming from it. Derived classes override <see cref="CanTransitionTo(TState)"/> and the
/// pre- and post-transition hooks.</remarks>
/// <typeparam name="TState">The type of the state managed by the aggregate. Must implement <see cref="IState"/>.</typeparam>
public abstract class AggregateStateContext<TState> : Aggregate, IStateContext<TState>
	where TState : class, IState
{
	private readonly Machine _machine;

	/// <summary>
	/// Initializes a new instance of the <see cref="AggregateStateContext{TState}"/> class.
	/// </summary>
	/// <param name="initialState">The initial state of the aggregate.</param>
	/// <remarks>The initial state is not a transition: no hook runs and no event is raised (a derived class is not
	/// constructed yet); the state only enters its context.</remarks>
	protected AggregateStateContext(TState initialState) => _machine = new Machine(initialState, this);

	/// <inheritdoc/>
	public TState CurrentState => _machine.CurrentState;

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioning
	{
		add => _machine.StateTransitioning += value;
		remove => _machine.StateTransitioning -= value;
	}

	/// <inheritdoc/>
	public event EventHandler<StateTransitionEventArgs>? StateTransitioned
	{
		add => _machine.StateTransitioned += value;
		remove => _machine.StateTransitioned -= value;
	}

	/// <inheritdoc/>
	public void TransitionToState(TState state) => _machine.TransitionToState(state);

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
	/// Override this method to push domain events for state changes.
	/// </summary>
	/// <param name="previousState">The previous state.</param>
	/// <param name="currentState">The current state.</param>
	protected virtual void OnStateTransitioned(TState? previousState, TState currentState) { }

	private sealed class Machine(TState initialState, AggregateStateContext<TState> aggregate)
		: StateContext<TState>(initialState, aggregate)
	{
		protected override bool CanTransitionTo(TState newState) => aggregate.CanTransitionTo(newState);

		protected override void OnStateTransitioning(TState? currentState, TState newState) =>
			aggregate.OnStateTransitioning(currentState, newState);

		protected override void OnStateTransitioned(TState? previousState, TState currentState) =>
			aggregate.OnStateTransitioned(previousState, currentState);
	}
}
