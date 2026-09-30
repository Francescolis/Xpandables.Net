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
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;

namespace System.Events.Data;

/// <summary>
/// Represents a snapshot of an event data.
/// </summary>
[DataRecord]
[Table("EventSnapshot", Schema = "Event")]
public sealed class DataEventSnapshot : DataEvent, IDataEventSnapshot
{
	/// <summary>
	/// Gets the owner of the event entity snapshot.
	/// </summary>
	[Column("OwnerId")]
	public required Guid OwnerId { get; init; }

	/// <summary>Gets the version of the owner's stream the snapshot was taken at.</summary>
	[Column("StreamVersion")]
	public long StreamVersion { get; init; } = -1;

	/// <summary>Gets the owner's business version when the snapshot was taken; <c>0</c> when unknown.</summary>
	[Column("BusinessVersion")]
	public int BusinessVersion { get; init; }

	/// <inheritdoc />
	[Column("EventData")]
	public required string EventData { get; init; }
}
