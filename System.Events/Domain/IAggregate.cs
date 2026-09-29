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

using System.Events.DomainEvents;

namespace System.Events.Domain;

/// <summary>
/// Represents an aggregate root in a domain-driven design (DDD) context,  providing event sourcing capabilities and
/// managing the state of a domain entity.
/// </summary>
/// <remarks>An aggregate is the central concept in event sourcing and domain-driven design,  encapsulating the
/// state and behavior of a domain entity. This interface defines  the contract for aggregates that support event
/// sourcing, including replaying  historical events, managing uncommitted events, and handling optimistic concurrency 
/// through stream versioning.</remarks>
public interface IAggregate : IEventSourcing
{
    /// <summary>
    /// Gets the unique identifier for the stream.
    /// </summary>
    Guid StreamId { get; }

    /// <summary>
    /// Gets the name of the stream associated with this instance.
    /// </summary>
    string StreamName { get; }

    /// <summary>
    /// The version of the aggregate's last event, uncommitted events included (0-based; -1 for a new aggregate).
    /// </summary>
    long StreamVersion { get; }

    /// <summary>
    /// Optional business versioning (separate from stream version).
    /// </summary>
    int BusinessVersion { get; }

    /// <summary>
    /// True if the aggregate has no identity yet.
    /// </summary>
    bool IsEmpty { get; }

    /// <summary>
    /// The persisted version: the version of the last event loaded from the store or committed (-1 for a new
    /// aggregate). <c>AggregateStore</c> appends the uncommitted events with it as the expected version.
    /// </summary>
    /// <remarks>An implementation that is not an <c>Aggregate</c> must track it itself, and, as an <c>IOriginator</c>,
    /// must set its identity and <see cref="StreamVersion"/> in <c>Restore</c>.</remarks>
    long ExpectedStreamVersion { get; }
}
