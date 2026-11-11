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

/// <summary>
/// A request to subscribe, under a name, to the events of every stream in commit order.
/// </summary>
/// <remarks>The subscription's checkpoint, lease and status live in the <c>EventSubscriptions</c> table under
/// <see cref="Name"/>: a restart continues after the checkpoint, which is saved after each batch (delivery is at least
/// once: a batch interrupted by a crash is delivered again). One instance per name delivers — the holder of the lease,
/// taken and renewed on database time, between two deliveries (keep each delivery well under half of
/// <see cref="SubscriptionOptions.LeaseDuration"/>, or another instance may deliver at the same time); another instance
/// waits and takes over when the lease is released (disposal, or the end of the subscription's cancellation token) or
/// expires. <see cref="IEventSubscriptionStore"/> lists, resets and resumes the subscriptions.</remarks>
public readonly record struct SubscribeToAllStreamsRequest
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SubscribeToAllStreamsRequest"/> struct.
    /// </summary>
    public SubscribeToAllStreamsRequest()
    {
    }

    /// <summary>
    /// Gets the subscription's name: 1 to 200 characters, not starting with <c>$</c> (reserved).
    /// </summary>
    /// <remarks>A name is unique in the database: the <c>EventSubscriptions</c> table is shared by every event store
    /// and every service using the <c>Event</c> schema of that database, and two of them subscribing under one name
    /// share one checkpoint and one lease, so each skips or replays the other's events. Give each store or service
    /// names of its own, for example prefixed with its name (<c>billing:order-projection</c>).</remarks>
    public readonly required string Name { get; init; }

    /// <summary>
    /// Gets where the subscription starts when it has no checkpoint yet; <see cref="SubscriptionStartFrom.Beginning"/> by
    /// default.
    /// </summary>
    public readonly SubscriptionStartFrom StartFrom { get; init; } = SubscriptionStartFrom.Beginning;

    /// <summary>
    /// Gets the wait between polls when there is nothing new; 1 second by default, 1 millisecond when zero or less, and
    /// at most <c>uint.MaxValue - 1</c> milliseconds (about 49.7 days, the longest <see cref="Task.Delay(TimeSpan)"/>).
    /// </summary>
    public readonly TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets the poison policy, the lease duration and the batch size.
    /// </summary>
    public readonly SubscriptionOptions Options { get; init; } = new();

    /// <summary>
    /// Gets the callback that receives each event with its position; the token ends with the subscription.
    /// </summary>
    public readonly required Func<EventEnvelope, CancellationToken, ValueTask> OnEvent { get; init; }
}
