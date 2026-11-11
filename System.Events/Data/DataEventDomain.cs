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
/// Represents a class for event data in a domain context.
/// </summary>
[DataRecord]
[Table("EventDomain", Schema = "Event")]
public sealed class DataEventDomain : DataEvent, IDataEventDomain
{
	/// <inheritdoc />
	[Column("StreamId")]
	public required Guid StreamId { get; init; }

	/// <inheritdoc />
	[Column("StreamVersion")]
	public required long StreamVersion { get; init; }

	/// <inheritdoc />
	[Column("StreamName")]
	[StringLength(500)]
	public required string StreamName { get; init; }

	/// <inheritdoc />
	[Column("TraceParent")]
	[StringLength(55)]
	public string? TraceParent { get; set; }

	/// <inheritdoc />
	[Column("TraceState")]
	[StringLength(256)]
	public string? TraceState { get; set; }

	/// <inheritdoc />
	[Column("EventData")]
	public required string EventData { get; init; }
}
