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
/// Represents a request to truncate an event stream up to a specified version.
/// </summary>
public readonly record struct TruncateStreamRequest
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TruncateStreamRequest"/> class.
    /// </summary>
    public TruncateStreamRequest()
    {
    }
    /// <summary>
    /// Gets the identifier of the event stream to truncate.
    /// </summary>
    public readonly required Guid StreamId { get; init; }

    /// <summary>
    /// Gets the version number before which all events should be truncated.
    /// </summary>
    /// <remarks>Events with a version less than this value are removed, but never past the latest snapshot: the value is
    /// clamped to that snapshot's stream version + 1, and a stream whose latest snapshot is missing or cannot be restored
    /// (a stream version below 0 or a business version below 1) is refused
    /// (<see cref="InvalidOperationException"/>). The stream's last event is always kept: it carries the stream's
    /// version. A value of 0 or less truncates nothing.</remarks>
    public readonly required long TruncateBeforeVersion { get; init; } = 0;
}