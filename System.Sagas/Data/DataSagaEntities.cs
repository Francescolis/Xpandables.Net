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

namespace System.Sagas.Data;

/// <summary>The row of a saga instance (table <c>Saga.SagaInstance</c>).</summary>
[DataRecord]
[Table("SagaInstance", Schema = "Saga")]
public sealed class DataSagaInstance
{
	/// <summary>Gets the instance's id.</summary>
	[Key]
	[Column("KeyId")]
	public required Guid KeyId { get; init; }

	/// <summary>Gets the saga's name.</summary>
	[Column("Name")]
	[StringLength(200)]
	public required string Name { get; init; }

	/// <summary>Gets the definition's version.</summary>
	[Column("DefinitionVersion")]
	public int DefinitionVersion { get; init; }

	/// <summary>Gets the correlation id of the flow that started the saga.</summary>
	[Column("CorrelationId")]
	[StringLength(100)]
	public required string CorrelationId { get; init; }

	/// <summary>Gets or sets the status, by name.</summary>
	[Column("Status")]
	[StringLength(50)]
	public required string Status { get; set; }

	/// <summary>Gets or sets the current state.</summary>
	[Column("CurrentState")]
	[StringLength(200)]
	public required string CurrentState { get; set; }

	/// <summary>Gets or sets the active steps, as JSON.</summary>
	[Column("ActiveSteps")]
	public required string ActiveSteps { get; set; }

	/// <summary>Gets or sets the compensation stack, as JSON.</summary>
	[Column("CompletedSteps")]
	public required string CompletedSteps { get; set; }

	/// <summary>Gets or sets whether the pivot step completed.</summary>
	[Column("PastPivot")]
	public bool PastPivot { get; set; }

	/// <summary>Gets or sets the data, as JSON.</summary>
	[Column("Data")]
	public required string Data { get; set; }

	/// <summary>Gets or sets the metadata, as JSON.</summary>
	[Column("Metadata")]
	public required string Metadata { get; set; }

	/// <summary>Gets or sets the version.</summary>
	[Column("Version")]
	public long Version { get; set; }

	/// <summary>Gets when the instance was created (UTC).</summary>
	[Column("CreatedOn")]
	public DateTime CreatedOn { get; init; }

	/// <summary>Gets or sets when the instance was last changed (UTC).</summary>
	[Column("UpdatedOn")]
	public DateTime UpdatedOn { get; set; }

	/// <summary>Gets or sets when the instance ended (UTC).</summary>
	[Column("CompletedOn")]
	public DateTime? CompletedOn { get; set; }

	/// <summary>Gets or sets when the deadline elapses (UTC).</summary>
	[Column("DeadlineOn")]
	public DateTime? DeadlineOn { get; set; }

	/// <summary>Gets or sets the end reason, by name.</summary>
	[Column("EndReason")]
	[StringLength(50)]
	public string? EndReason { get; set; }

	/// <summary>Gets or sets the end detail.</summary>
	[Column("EndDetail")]
	[StringLength(4000)]
	public string? EndDetail { get; set; }
}

/// <summary>A correlation key of a saga instance (table <c>Saga.SagaCorrelation</c>): unique per saga.</summary>
[DataRecord]
[Table("SagaCorrelation", Schema = "Saga")]
public sealed class DataSagaCorrelation
{
	/// <summary>Gets the saga's name.</summary>
	[Key]
	[Column("SagaName")]
	[StringLength(200)]
	public required string SagaName { get; init; }

	/// <summary>Gets the key.</summary>
	[Key]
	[Column("CorrelationKey")]
	[StringLength(200)]
	public required string CorrelationKey { get; init; }

	/// <summary>Gets the instance's id.</summary>
	[Column("SagaId")]
	public required Guid SagaId { get; init; }

	/// <summary>Gets the step of a command's key.</summary>
	[Column("Step")]
	[StringLength(200)]
	public string? Step { get; init; }

	/// <summary>Gets when the key was added (UTC).</summary>
	[Column("CreatedOn")]
	public DateTime CreatedOn { get; init; }
}

/// <summary>An audit record of a saga instance (table <c>Saga.SagaHistory</c>).</summary>
[DataRecord]
[Table("SagaHistory", Schema = "Saga")]
public sealed class DataSagaHistory
{
	/// <summary>Gets the record's id.</summary>
	[Key]
	[Column("KeyId")]
	public required Guid KeyId { get; init; }

	/// <summary>Gets the instance's id.</summary>
	[Column("SagaId")]
	public required Guid SagaId { get; init; }

	/// <summary>Gets the saga's name.</summary>
	[Column("SagaName")]
	[StringLength(200)]
	public required string SagaName { get; init; }

	/// <summary>Gets the instance's version the record was written with.</summary>
	[Column("Version")]
	public long Version { get; init; }

	/// <summary>Gets the record's position in its change.</summary>
	[Column("Position")]
	public int Position { get; init; }

	/// <summary>Gets the kind, by name.</summary>
	[Column("Kind")]
	[StringLength(50)]
	public required string Kind { get; init; }

	/// <summary>Gets the state before the change.</summary>
	[Column("FromState")]
	[StringLength(200)]
	public string? FromState { get; init; }

	/// <summary>Gets the state after the change.</summary>
	[Column("ToState")]
	[StringLength(200)]
	public string? ToState { get; init; }

	/// <summary>Gets the step.</summary>
	[Column("Step")]
	[StringLength(200)]
	public string? Step { get; init; }

	/// <summary>Gets the id of the message that caused the change.</summary>
	[Column("EventId")]
	public Guid? EventId { get; init; }

	/// <summary>Gets the name of the message that caused the change.</summary>
	[Column("EventName")]
	[StringLength(200)]
	public string? EventName { get; init; }

	/// <summary>Gets the correlation id of the message that caused the change.</summary>
	[Column("CorrelationId")]
	[StringLength(100)]
	public string? CorrelationId { get; init; }

	/// <summary>Gets the detail.</summary>
	[Column("Detail")]
	[StringLength(4000)]
	public string? Detail { get; init; }

	/// <summary>Gets when the change happened (UTC).</summary>
	[Column("CreatedOn")]
	public DateTime CreatedOn { get; init; }
}
