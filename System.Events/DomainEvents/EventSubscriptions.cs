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
namespace System.Events.DomainEvents;

/// <summary>The status of a named all-streams subscription.</summary>
public enum EventSubscriptionStatus
{
	/// <summary>Delivering, or waiting for events or for its lease.</summary>
	Active,

	/// <summary>Stopped by its poison policy at the event after its checkpoint, until <see cref="IEventSubscriptionStore.ResumeAsync"/>.</summary>
	Faulted,
}

/// <summary>The state of a named all-streams subscription.</summary>
/// <param name="Name">The subscription's name.</param>
/// <param name="Position">Its checkpoint: the position of the last delivered event.</param>
/// <param name="Status">Its status.</param>
/// <param name="Owner">The instance holding its lease, if any.</param>
/// <param name="LeaseUntil">Until when the lease holds (UTC, database time).</param>
/// <param name="Failures">The failed deliveries of the event after the checkpoint, in a row.</param>
/// <param name="LastError">The last delivery failure, if any.</param>
/// <param name="UpdatedOn">When the state last changed (UTC).</param>
public sealed record EventSubscriptionInfo(
	string Name,
	EventPosition Position,
	EventSubscriptionStatus Status,
	string? Owner,
	DateTime? LeaseUntil,
	int Failures,
	string? LastError,
	DateTime UpdatedOn);

/// <summary>
/// Lists the named all-streams subscriptions, moves their checkpoint and resumes a faulted one.
/// </summary>
/// <remarks>Registered (scoped) by <c>AddXEventStore()</c>, over the events unit of work. A running subscription reads its
/// checkpoint and status at every poll, and saves its checkpoint only if it has not changed since: a reset takes effect at
/// its next poll, and a batch in flight does not overwrite it.</remarks>
public interface IEventSubscriptionStore
{
	/// <summary>Lists the subscriptions, by name.</summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The subscriptions.</returns>
	Task<IReadOnlyList<EventSubscriptionInfo>> ListAsync(CancellationToken cancellationToken = default);

	/// <summary>Moves a subscription's checkpoint, and clears its failures.</summary>
	/// <param name="name">The subscription.</param>
	/// <param name="position">The new checkpoint: delivery continues after it.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="false"/> when there is no such subscription.</returns>
	Task<bool> ResetPositionAsync(string name, EventPosition position, CancellationToken cancellationToken = default);

	/// <summary>Resumes a faulted subscription at its checkpoint, with its failures cleared.</summary>
	/// <param name="name">The subscription.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="false"/> when there is no such subscription.</returns>
	Task<bool> ResumeAsync(string name, CancellationToken cancellationToken = default);
}
