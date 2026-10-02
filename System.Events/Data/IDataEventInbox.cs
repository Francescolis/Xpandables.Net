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
namespace System.Events.Data;

/// <summary>
/// Represents an event inbox for an entity, providing access to the consumer identifier.
/// Inbox entity contract used for idempotent consumption metadata.
/// </summary>
public interface IDataEventInbox : IDataEvent
{
    /// <summary>
    /// Gets the error message associated with the event entity.
    /// </summary>
    string? ErrorMessage { get; set; }

    /// <summary>
    /// Gets the number of processing attempts made for the event by its consumer; every accepted receive counts as an
    /// attempt.
    /// </summary>
    int AttemptCount { get; set; }

    /// <summary>
    /// When the next attempt should be made to process the event.
    /// </summary>
    DateTime? NextAttemptOn { get; set; }

    /// <summary>
    /// Identifier of the receive that holds the event for processing (<c>InboxReceiveResult.ClaimId</c>);
    /// <see langword="null"/> when no receiver holds it.
    /// </summary>
    Guid? ClaimId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the consumer associated with this instance.
    /// Logical consumer/handler name (part of the idempotency key).
    /// </summary>
    string Consumer { get; set; }
}