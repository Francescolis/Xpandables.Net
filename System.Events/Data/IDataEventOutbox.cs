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
/// Represents an integration for handling entity events with error information.
/// </summary>
/// <remarks>This interface extends <see cref="IDataEvent"/> to include error handling capabilities.
/// Implementations should provide the error message associated with the event entity, if any.</remarks>
public interface IDataEventOutbox : IDataEvent
{
    /// <summary>
    /// Gets the error message associated with the event entity.
    /// </summary>
    string? ErrorMessage { get; set; }

    /// <summary>
    /// Gets the number of publish attempts made for the current operation.
    /// </summary>
    int AttemptCount { get; set; }

    /// <summary>
    /// When the next attempt should be made to process the event.
    /// </summary>
    DateTime? NextAttemptOn { get; set; }

    /// <summary>
    /// Identifier of the scheduler instance that claims the event for processing.
    /// </summary>
    Guid? ClaimId { get; set; }

    /// <summary>
    /// Gets the JSON data associated with this instance.
    /// </summary>
    string EventData { get; }

    /// <summary>
    /// Gets or sets the ordering key of the event (<see cref="IntegrationEvents.IIntegrationEvent.OrderingKey"/>).
    /// An event is not claimed while an earlier event with the same key is still to be delivered.
    /// </summary>
    string? OrderingKey { get; set; }

    /// <summary>
    /// The maximum length of <see cref="OrderingKey"/>, as stored by the built-in table scripts.
    /// </summary>
    const int OrderingKeyMaxLength = 256;
}