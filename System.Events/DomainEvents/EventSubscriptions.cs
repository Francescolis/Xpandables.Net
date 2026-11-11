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
/// checkpoint and status at every poll, and saves its checkpoint only while it holds the lease and the checkpoint has not
/// changed since: a reset takes effect at its next poll, and a batch in flight does not overwrite it. Names starting with
/// <c>$</c> are the library's own leases: they are not listed, and are refused.</remarks>
public interface IEventSubscriptionStore
{
	/// <summary>Lists the subscriptions, by name.</summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The subscriptions.</returns>
	/// <exception cref="InvalidOperationException">A row holds a status or a position the library does not write (the
	/// message names it).</exception>
	Task<IReadOnlyList<EventSubscriptionInfo>> ListAsync(CancellationToken cancellationToken = default);

	/// <summary>Moves a subscription's checkpoint, clears its failures and releases its lease (a batch in flight stops
	/// without saving, even one that started from <paramref name="position"/>).</summary>
	/// <param name="name">The subscription.</param>
	/// <param name="position">The new checkpoint: delivery continues after it.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="false"/> when there is no such subscription.</returns>
	/// <exception cref="ArgumentException"><paramref name="name"/> starts with <c>$</c> (reserved).</exception>
	Task<bool> ResetPositionAsync(string name, EventPosition position, CancellationToken cancellationToken = default);

	/// <summary>Resumes a faulted subscription at its checkpoint, with its failures cleared.</summary>
	/// <param name="name">The subscription.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="false"/> when there is no such subscription.</returns>
	/// <exception cref="ArgumentException"><paramref name="name"/> starts with <c>$</c> (reserved).</exception>
	Task<bool> ResumeAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>An event delivered by an all-streams subscription, with its position in commit order.</summary>
/// <param name="Event">The event.</param>
/// <param name="Position">Its position: the subscription's checkpoint once the batch it belongs to is delivered.</param>
public readonly record struct EventEnvelope(IDomainEvent Event, EventPosition Position);

/// <summary>Where a named subscription starts when it has no checkpoint yet.</summary>
public enum SubscriptionStartFrom
{
	/// <summary>At the first event of the store.</summary>
	Beginning,

	/// <summary>After the last event committed when the subscription is first created.</summary>
	End,
}

/// <summary>What a subscription does with an event whose delivery keeps failing.</summary>
public sealed class SubscriptionErrorPolicy
{
	private SubscriptionErrorPolicy(int maxAttempts, bool deadLetters)
	{
		MaxAttempts = maxAttempts;
		DeadLetters = deadLetters;
	}

	/// <summary>Gets the deliveries of one event tried before the policy applies.</summary>
	public int MaxAttempts { get; }

	/// <summary>Gets whether the event is skipped to the dead letters (<see langword="true"/>) or the subscription stops
	/// (<see langword="false"/>).</summary>
	public bool DeadLetters { get; }

	/// <summary>Retries the event, then stops the subscription: it becomes <see cref="EventSubscriptionStatus.Faulted"/>
	/// with the error, until <see cref="IEventSubscriptionStore.ResumeAsync"/>.</summary>
	/// <param name="maxAttempts">The deliveries tried; 1 or more.</param>
	/// <returns>The policy.</returns>
	public static SubscriptionErrorPolicy Retry(int maxAttempts = 10)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
		return new SubscriptionErrorPolicy(maxAttempts, deadLetters: false);
	}

	/// <summary>Retries the event, then writes its id, position and error to <c>EventSubscriptionDeadLetters</c> and goes
	/// on with the next one.</summary>
	/// <param name="maxAttempts">The deliveries tried; 1 or more.</param>
	/// <returns>The policy.</returns>
	public static SubscriptionErrorPolicy SkipToDeadLetter(int maxAttempts = 10)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
		return new SubscriptionErrorPolicy(maxAttempts, deadLetters: true);
	}
}

/// <summary>The options of a named all-streams subscription.</summary>
public sealed record SubscriptionOptions
{
	/// <summary>Gets what happens to an event whose delivery keeps failing; <c>Retry(10)</c> by default.</summary>
	public SubscriptionErrorPolicy OnError { get; init; } = SubscriptionErrorPolicy.Retry();

	/// <summary>Gets how long a lease holds without renewal (whole seconds, on database time); 30 seconds by default, from
	/// 1 second to <see cref="int.MaxValue"/> seconds. An instance renews it at every poll, and inside a batch, between
	/// two deliveries, once half of it has elapsed (a batch stops when it is lost); another instance takes over once it
	/// expires. Keep each delivery well under half of it: a longer one lets the lease expire while it runs.</summary>
	public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromSeconds(30);

	/// <summary>Gets the events read and delivered per poll (the checkpoint is saved after each batch); 100 by default.</summary>
	public int BatchSize { get; init; } = 100;
}
