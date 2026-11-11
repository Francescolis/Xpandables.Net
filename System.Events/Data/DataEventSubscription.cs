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
/// The state of a named all-streams subscription: its checkpoint, the instance that holds its lease and until when (on
/// database time), its status and its last failure.
/// </summary>
[DataRecord]
[Table("EventSubscriptions", Schema = "Event")]
internal sealed class DataEventSubscription
{
	/// <summary>The subscription's name; a name starting with <c>$</c> is reserved (the retention lease).</summary>
	[Key]
	[Column("Name")]
	[StringLength(200)]
	public required string Name { get; init; }

	/// <summary>The checkpoint: the position of the last delivered event (<see cref="DomainEvents.EventPosition.ToString"/>).</summary>
	[Column("Position")]
	[StringLength(100)]
	public required string Position { get; set; }

	/// <summary>The instance holding the lease, if any.</summary>
	[Column("Owner")]
	[StringLength(200)]
	public string? Owner { get; set; }

	/// <summary>Until when the lease holds, on database time.</summary>
	[Column("LeaseUntil")]
	public DateTime? LeaseUntil { get; set; }

	/// <summary><c>ACTIVE</c>, or <c>FAULTED</c> once the poison policy stopped it.</summary>
	[Column("Status")]
	[StringLength(50)]
	public string Status { get; set; } = EventSubscriptionStore.Active;

	/// <summary>The failed deliveries of the event after the checkpoint, in a row.</summary>
	[Column("Failures")]
	public int Failures { get; set; }

	/// <summary>The last delivery failure, if any.</summary>
	[Column("LastError")]
	[StringLength(4000)]
	public string? LastError { get; set; }

	/// <summary>When the row last changed.</summary>
	[Column("UpdatedOn")]
	public DateTime UpdatedOn { get; set; }
}

/// <summary>An event a subscription skipped under <c>SubscriptionErrorPolicy.SkipToDeadLetter</c>.</summary>
[DataRecord]
[Table("EventSubscriptionDeadLetters", Schema = "Event")]
internal sealed class DataEventSubscriptionDeadLetter
{
	/// <summary>The subscription.</summary>
	[Key]
	[Column("SubscriptionName")]
	[StringLength(200)]
	public required string SubscriptionName { get; init; }

	/// <summary>The skipped event.</summary>
	[Key]
	[Column("EventId")]
	public required Guid EventId { get; init; }

	/// <summary>The event's position.</summary>
	[Column("Position")]
	[StringLength(100)]
	public required string Position { get; init; }

	/// <summary>The last delivery failure.</summary>
	[Column("Error")]
	[StringLength(4000)]
	public required string Error { get; init; }

	/// <summary>When the event was dead-lettered, from the store's clock.</summary>
	[Column("CreatedOn")]
	public required DateTime CreatedOn { get; init; }
}
