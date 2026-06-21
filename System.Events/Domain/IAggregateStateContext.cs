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
using System.ComponentModel;

namespace System.Events.Domain;

/// <summary>
/// Event arguments for state transition events.
/// </summary>
[Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "<Pending>")]
public readonly record struct StateTransitionEventArgs
{
	/// <summary>
	/// Gets the state that was active prior to the current state.
	/// </summary>
	public readonly required IAggregateState? PreviousState { get; init; }
	/// <summary>
	/// Gets the new state to which the system transitions.
	/// </summary>
	public readonly required IAggregateState NewState { get; init; }
	/// <summary>
	/// Gets the date and time of the transition.
	/// </summary>
	public readonly required DateTimeOffset TransitionTime { get; init; }
}

/// <summary>
/// Represents a context that holds the current state and allows 
/// transitioning to a new state.
/// </summary>
public interface IAggregateStateContext
{
	/// <summary>
	/// Gets the current state.
	/// </summary>
	IAggregateState CurrentState { get; }

	/// <summary>
	/// Event raised when a state transition begins.
	/// </summary>
	event EventHandler<StateTransitionEventArgs>? StateTransitioning;

	/// <summary>
	/// Event raised when a state transition completes successfully.
	/// </summary>
	event EventHandler<StateTransitionEventArgs>? StateTransitioned;

	/// <summary>
	/// Transitions to the specified state.
	/// </summary>
	/// <param name="state">The state to transition to.</param>
	void TransitionToState(IAggregateState state);
}

/// <summary>
/// Represents a context that holds the current state of 
/// type <typeparamref name="TState"/> and allows transitioning to a new state.
/// </summary>
/// <typeparam name="TState">The type of the state.</typeparam>
public interface IStateContext<TState> : IAggregateStateContext
	where TState : class, IAggregateState
{
	/// <summary>
	/// Gets the current state of type <typeparamref name="TState"/>.
	/// </summary>
	new TState CurrentState { get; }

	/// <summary>
	/// Transitions to the specified state of type <typeparamref name="TState"/>.
	/// </summary>
	/// <param name="state">The state to transition to.</param>
	void TransitionToState(TState state);

	[EditorBrowsable(EditorBrowsableState.Never)]
	IAggregateState IAggregateStateContext.CurrentState => CurrentState;

	[EditorBrowsable(EditorBrowsableState.Never)]
	void IAggregateStateContext.TransitionToState(IAggregateState state) =>
		TransitionToState((TState)state);
}
