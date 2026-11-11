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

namespace System.Events.Data;

/// <summary>
/// Represents a domain event associated with an entity, providing event metadata and data payload for event-driven
/// operations.
/// </summary>
/// <remarks>DataEvent is the base class of the stored event rows (<see cref="DataEventDomain"/>,
/// <see cref="DataEventSnapshot"/>, <see cref="DataEventOutbox"/>, <see cref="DataEventInbox"/>). It holds the columns
/// they share: the key, the event name, the status, the causation and correlation identifiers, the creation, update and
/// deletion dates, and the database-generated sequence.</remarks>
public abstract class DataEvent : IDataEvent
{
	/// <summary>
	/// Initializes a new instance of <see cref="DataEvent" />.
	/// </summary>
	protected DataEvent() { }

	/// <inheritdoc />
	[Column("Status")]
	[StringLength(50)]
	public string Status { get; set; } = nameof(EventStatus.ACTIVE);

	/// <inheritdoc/>
	[Column("CausationId")]
	[StringLength(100)]
	public string? CausationId { get; init; }

	/// <inheritdoc/>
	[Column("CorrelationId")]
	[StringLength(100)]
	public string? CorrelationId { get; init; }

	/// <inheritdoc />
	[Column("CreatedOn")]
	public DateTime CreatedOn { get; set; } = DateTime.UtcNow;

	/// <inheritdoc />
	[Column("UpdatedOn")]
	public DateTime? UpdatedOn { get; set; }

	/// <inheritdoc />
	[Column("DeletedOn")]
	public DateTime? DeletedOn { get; set; }

	/// <inheritdoc/>
	[NotMapped]
	public bool IsDeleted => Status == nameof(EventStatus.DELETED);

	/// <inheritdoc />
	[Key]
	[Column("KeyId")]
	public required Guid KeyId { get; init; }

	/// <inheritdoc />
	public void SetStatus(string status, DateTime now)
	{
		Status = status;
		DeletedOn = status == nameof(EventStatus.DELETED)
			? now
			: null;
	}
	/// <inheritdoc />
	[Column("EventName")]
	[StringLength(500)]
	public required string EventName { get; init; }

	/// <inheritdoc />
	[Column("EventVersion")]
	public int EventVersion { get; init; } = 1;

	/// <inheritdoc />
	[Column("Sequence"), DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public long Sequence { get; init; }
}
