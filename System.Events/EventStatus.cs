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
namespace System.Events;

/// <summary>
/// Represents the status of an event, providing a set of predefined values that indicate the current state of an
/// entity.
/// </summary>
/// <remarks>The EventStatus type offers a strongly-typed approach to working with event statuses, supporting
/// implicit conversions to and from strings for seamless integration with string-based APIs. It includes utility
/// methods for validating status names and determining whether a status is active, terminal, or transitional.
/// Predefined statuses include ACTIVE, PENDING, PROCESSING, DELETED, ACCEPTED, SUSPENDED, ONERROR, PUBLISHED, and
/// DUPLICATE.</remarks>
public enum EventStatus
{
	/// <summary>
	/// The event is currently active and operational.
	/// This status indicates that the event is in a normal state and can be processed or handled as expected.
	/// </summary>
	ACTIVE,

	/// <summary>
	/// The event has been accepted and is awaiting further processing or action.
	/// </summary>
	ACCEPTED,

	/// <summary>
	/// The event is a duplicate of an existing event and may not require further processing.
	/// </summary>
	DUPLICATE,

	/// <summary>
	/// The event is pending and has not yet been processed or completed.
	/// </summary>
	PENDING,

	/// <summary>
	/// The event is currently being processed and is in an intermediate state.
	/// </summary>
	PROCESSING,

	/// <summary>
	/// The event has been deleted and is no longer active or available for processing.
	/// </summary>
	DELETED,

	/// <summary>
	/// The event has been suspended and is temporarily inactive.
	/// </summary>
	SUSPENDED,

	/// <summary>
	/// The event has encountered an error during processing and requires attention or intervention.
	/// </summary>
	ONERROR,

	/// <summary>
	/// The event has been processed and published successfully, indicating that it has completed its lifecycle.
	/// </summary>
	PROCESSED
}
