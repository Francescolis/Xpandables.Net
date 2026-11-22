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
using System.Events;
using System.Events.IntegrationEvents;
using System.Text.Json.Serialization;

namespace System.Sagas;

/// <summary>
/// A message a saga sends to itself, or an operator to a saga, through the outbox: it names its instance. One inbox
/// consumer of the engine (<c>saga:messages</c>) receives them for every saga.
/// </summary>
public interface ISagaMessage : IIntegrationEvent
{
	/// <summary>Gets the instance's id.</summary>
	Guid SagaId { get; }

	/// <summary>Gets the saga's name.</summary>
	string SagaName { get; }
}

/// <summary>A step's timeout (or retry delay) elapsed. Ignored unless the step is still active with this token.</summary>
[EventName("Xpandables.Sagas.TimeoutElapsed")]
public sealed record SagaTimeoutElapsed : IntegrationEvent, ISagaMessage
{
	/// <inheritdoc/>
	public required Guid SagaId { get; init; }

	/// <inheritdoc/>
	public required string SagaName { get; init; }

	/// <summary>Gets the step.</summary>
	public required string Step { get; init; }

	/// <summary>Gets the token the step was armed with.</summary>
	public required Guid Token { get; init; }

	/// <summary>Gets whether it is a retry delay (the step is sent again) rather than a timeout.</summary>
	public bool IsRetry { get; init; }
}

/// <summary>The saga's deadline elapsed.</summary>
[EventName("Xpandables.Sagas.DeadlineElapsed")]
public sealed record SagaDeadlineElapsed : IntegrationEvent, ISagaMessage
{
	/// <inheritdoc/>
	public required Guid SagaId { get; init; }

	/// <inheritdoc/>
	public required string SagaName { get; init; }
}

/// <summary>A request to cancel a saga (<see cref="ISagaManager.CancelAsync"/>).</summary>
[EventName("Xpandables.Sagas.CancellationRequested")]
public sealed record SagaCancellationRequested : IntegrationEvent, ISagaMessage
{
	/// <inheritdoc/>
	public required Guid SagaId { get; init; }

	/// <inheritdoc/>
	public required string SagaName { get; init; }

	/// <summary>Gets the reason.</summary>
	public required string Reason { get; init; }

	/// <summary>Gets who asked (an operator's name), when known.</summary>
	public string? RequestedBy { get; init; }
}

/// <summary>A request to resume a failed saga (<see cref="ISagaManager.RetryAsync"/>).</summary>
[EventName("Xpandables.Sagas.RetryRequested")]
public sealed record SagaRetryRequested : IntegrationEvent, ISagaMessage
{
	/// <inheritdoc/>
	public required Guid SagaId { get; init; }

	/// <inheritdoc/>
	public required string SagaName { get; init; }

	/// <summary>Gets who asked (an operator's name), when known.</summary>
	public string? RequestedBy { get; init; }
}

/// <summary>
/// The JSON metadata of the messages of Xpandables.Sagas. Add it to the application's resolvers
/// (<c>options.TypeInfoResolverChain.Add(SagaJsonContext.Default)</c>): the outbox writes these messages through the
/// registered <c>IJsonSerializerContext</c>. <c>AddXSagas()</c> checks it at startup.
/// </summary>
[JsonSerializable(typeof(SagaTimeoutElapsed))]
[JsonSerializable(typeof(SagaDeadlineElapsed))]
[JsonSerializable(typeof(SagaCancellationRequested))]
[JsonSerializable(typeof(SagaRetryRequested))]
public sealed partial class SagaJsonContext : JsonSerializerContext;

/// <summary>The JSON of the columns of a saga instance (its active steps, compensation stack and metadata).</summary>
[JsonSerializable(typeof(List<SagaActiveStep>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Dictionary<string, string?>))]
internal sealed partial class SagaStateJsonContext : JsonSerializerContext;
