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
/// Represents a request to subscribe to all event streams, starting from a specified global position.
/// </summary>
/// <remarks>Use this type to initiate a subscription that receives events from all streams, beginning at the
/// given position. The subscription will invoke the provided callback for each event received. This request is
/// typically used in event sourcing or message-driven systems to process or react to all events in the
/// system.</remarks>
public readonly record struct SubscribeToAllStreamsRequest
{
    /// <summary>
    /// Initializes a new instance of the SubscribeToAllRequest class.
    /// </summary>
    public SubscribeToAllStreamsRequest()
    {
    }

    /// <summary>
    /// Gets the starting position to subscribe from (inclusive).
    /// </summary>
    /// <remarks>The stored events from this global position on are delivered first, then each new one (once
    /// <see cref="CommitLag"/> has passed). A position after the current one delivers only the events stored from then
    /// on.</remarks>
    public readonly required long FromPosition { get; init; } = 0;

    /// <summary>
    /// Gets the interval at which polling operations are performed.
    /// </summary>
    /// <remarks>The default value is set to 1 second; a value of zero or less polls every millisecond.</remarks>
    public readonly TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets how long an event must have been stored before it is delivered. The default is 5 seconds.
    /// </summary>
    /// <remarks>Global positions are assigned when an event is inserted, not when its transaction commits: a transaction
    /// that commits after a later one's would otherwise be skipped once the subscription moved past its position. Waiting
    /// this long lets such transactions commit first. A transaction slower than the lag can still be skipped;
    /// <see cref="TimeSpan.Zero"/> turns the lag off.</remarks>
    public readonly TimeSpan CommitLag { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the callback function to invoke when an event is received.
    /// </summary>
    public readonly required Func<IDomainEvent, ValueTask> OnEvent { get; init; }
}