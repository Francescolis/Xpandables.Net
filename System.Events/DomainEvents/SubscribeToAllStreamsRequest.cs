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
    /// <remarks>If the specified position is less than the current global position, historical events
    /// will be replayed from that position onward. If it is equal to the current position,
    /// events will be received in real-time as they are appended to any stream.</remarks>
    public readonly required long FromPosition { get; init; } = 0;

    /// <summary>
    /// Gets the interval at which polling operations are performed.
    /// </summary>
    /// <remarks>The default value is set to 1 second.</remarks> 
    public readonly TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets the callback function to invoke when an event is received.
    /// </summary>
    public readonly required Func<IDomainEvent, ValueTask> OnEvent { get; init; }

    /// <summary>
    /// Gets the callback invoked when the subscription stops on a failure — the callback threw, or the store
    /// failed with a non-transient error (transient ones are retried at the next poll).
    /// </summary>
    /// <remarks>Without it, the failure is rethrown when the subscription is disposed. It used to end the
    /// subscription silently.</remarks>
    public readonly Func<Exception, ValueTask>? OnError { get; init; }

    /// <summary>
    /// Gets how long a missing position is waited for before it is taken as a rolled-back transaction.
    /// </summary>
    /// <remarks>Positions are allocated when an event is inserted, not when its transaction commits: a
    /// position can appear after later ones have been read. The subscription waits for it, at most this long,
    /// instead of skipping its event for good. Set it above the duration of the longest transaction that
    /// appends events. Hard-deleting the latest events of the log also leaves positions that will never be
    /// filled: the next event after them is delivered once it is older than this delay. The default is 10
    /// seconds.</remarks>
    public readonly TimeSpan GapTimeout { get; init; } = TimeSpan.FromSeconds(10);
}