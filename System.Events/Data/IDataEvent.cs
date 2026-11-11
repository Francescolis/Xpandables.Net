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
/// Represents an event associated with an entity, providing access to event metadata and data payload.
/// </summary>
/// <remarks>Implementations of this interface expose information about a stored event row, including its key, name,
/// status, causation and correlation identifiers, dates and sequence number.</remarks>
public interface IDataEvent
{
	/// <summary>
	/// Gets the object unique identity.
	/// </summary>
	Guid KeyId { get; }

	/// <summary>  
	/// Get a value indicating the state of the underlying instance.  
	/// </summary>  
	string Status { get; set; }

	/// <summary>
	/// Gets the identifier of the event that caused this event (for causation tracking).
	/// </summary>
	/// <remarks>Null if this event was not caused by another event.</remarks>
	string? CausationId { get; init; }

	/// <summary>
	/// Gets the correlation identifier for tracking related events across streams.
	/// </summary>
	/// <remarks>Null if this event is not part of a correlated flow.</remarks>
	string? CorrelationId { get; init; }

	/// <summary>  
	/// Gets the creation date of the underlying instance.  
	/// </summary>  
	/// <remarks>The stores set it to the time of the insert, from their <see cref="TimeProvider"/>, replacing the value a
	/// converter returns: the all-streams commit lag needs the insert time.</remarks>
	DateTime CreatedOn { get; set; }

	/// <summary>  
	/// Gets the last update date of the underlying instance if exist.  
	/// </summary>  
	DateTime? UpdatedOn { get; set; }

	/// <summary>  
	/// Gets the deletion date of the underlying instance if exist.  
	/// </summary>  
	DateTime? DeletedOn { get; set; }

	/// <summary>
	/// Gets a value indicating whether the entity has been marked as deleted.
	/// </summary>
	bool IsDeleted { get; }

	/// <summary>  
	/// Sets the status of the underlying instance.  
	/// </summary>  
	/// <param name="status">The new status.</param>
	/// <param name="now">The time a deletion is stamped with (<see cref="DeletedOn"/>), from the store's clock.</param>
	/// <remarks><see cref="DataEvent"/> stamps <see cref="DeletedOn"/> with <paramref name="now"/> for the <c>DELETED</c>
	/// status (and clears it for any other).</remarks>
	void SetStatus(string status, DateTime now);

	/// <summary>
	/// Gets the name of the event associated with the current instance.
	/// </summary>
	string EventName { get; }

	/// <summary>
	/// Gets the version the event's payload was written at (<see cref="EventNameAttribute.Version"/>); a row older than its
	/// event type's version is upcast when it is read.
	/// </summary>
	int EventVersion { get; }

	/// <summary>
	/// Gets the current sequence number associated with the instance, which is used to track the order of events.
	/// </summary>
	long Sequence { get; }
}
