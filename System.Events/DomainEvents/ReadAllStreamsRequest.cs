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
/// Represents a request to read the events of every stream in commit order, after a position.
/// </summary>
public readonly record struct ReadAllStreamsRequest
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ReadAllStreamsRequest"/> struct.
    /// </summary>
    public ReadAllStreamsRequest()
    {
    }

    /// <summary>
    /// Gets the position after which events are read (exclusive): the <see cref="EnvelopeResult.Position"/> of an earlier
    /// read, or <see cref="EventPosition.Start"/> (the default) to read from the first event.
    /// </summary>
    public readonly EventPosition After { get; init; }

    /// <summary>
    /// Gets the maximum number of events to read; 0 or less reads every event after <see cref="After"/>.
    /// </summary>
    public readonly int MaxCount { get; init; }
}
