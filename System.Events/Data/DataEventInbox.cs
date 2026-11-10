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
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;

namespace System.Events.Data;

/// <summary>
/// Represents an event in the inbox used for tracking the processing state, attempts, and error information of an
/// entity event within the event-driven system.
/// </summary>
/// <remarks>Use this class to monitor and manage the lifecycle of entity events that require reliable processing,
/// including retry attempts and error handling. This type is typically used in scenarios where event delivery
/// guarantees and processing status tracking are required.</remarks>
[DataRecord]
[Table("EventInbox", Schema = "Event")]
public sealed class DataEventInbox : DataEvent, IDataEventInbox
{
	/// <summary>
	/// Constructs a new instance of the <see cref="DataEventInbox" /> class.
	/// </summary>
	public DataEventInbox() => SetStatus(nameof(EventStatus.PROCESSING), default); // not a deletion: no time is stamped

	/// <inheritdoc/>
	[Column("ErrorMessage")]
	[StringLength(4000)]
	public string? ErrorMessage { get; set; }

	/// <inheritdoc/>
	[Column("AttemptCount")]
	public int AttemptCount { get; set; }

	/// <inheritdoc/>
	[Column("NextAttemptOn")]
	public DateTime? NextAttemptOn { get; set; }

	/// <inheritdoc/>
	[Column("ClaimId")]
	public Guid? ClaimId { get; set; }

	/// <inheritdoc/>
	/// <remarks>Part of the key with <c>KeyId</c>: every consumer of an event has its own inbox row.</remarks>
	[Key]
	[Column("Consumer")]
	[StringLength(500)]
	public string Consumer { get; set; } = string.Empty;
}
