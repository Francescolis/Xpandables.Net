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
    /// Gets the number of publish attempts made for the event; a claim counts as an attempt.
    /// </summary>
    int AttemptCount { get; set; }

    /// <summary>
    /// Gets the number of times a consumer deferred the event (another receiver held it, it waited for its retry, or it is
    /// suspended for that consumer): a
    /// deferral does not count as an attempt until <c>SchedulerOptions.MaxDeferrals</c>.
    /// </summary>
    int DeferralCount { get; set; }

    /// <summary>
    /// When the next attempt should be made to process the event.
    /// </summary>
    DateTime? NextAttemptOn { get; set; }

    /// <summary>
    /// Identifier of the claim that holds the event for processing (<c>OutboxClaim.ClaimId</c>); <see langword="null"/>
    /// when no claim holds it.
    /// </summary>
    Guid? ClaimId { get; set; }

    /// <summary>
    /// Gets or sets the W3C <c>traceparent</c> of the activity current when the event was stored, or
    /// <see langword="null"/> when there was none: the delivery of the event continues that trace.
    /// </summary>
    string? TraceParent { get; set; }

    /// <summary>
    /// Gets or sets the W3C <c>tracestate</c> stored with <see cref="TraceParent"/>, or <see langword="null"/>; one wider
    /// than 256 characters is not kept.
    /// </summary>
    string? TraceState { get; set; }

    /// <summary>
    /// Gets the key that orders the delivery of the event (<c>IIntegrationEvent.PartitionKey</c>); <see langword="null"/>
    /// for an event delivered without order.
    /// </summary>
    string? PartitionKey { get; }

    /// <summary>
    /// Gets the JSON data associated with this instance.
    /// </summary>
    string EventData { get; }
}