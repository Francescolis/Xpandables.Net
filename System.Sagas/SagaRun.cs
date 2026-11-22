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
using System.Collections.Immutable;
using System.Events.IntegrationEvents;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Sagas;

/// <summary>The working state of one decision: the instance being changed, and what the change writes and sends. It is
/// also the context the saga's actions see.</summary>
internal sealed class SagaRun<TData> : ISagaContext<TData>
	where TData : class, new()
{
	private readonly SagaDefinitionCore _definition;
	private readonly JsonTypeInfo<TData> _typeInfo;
	private readonly SagaInstance? _original;
	private readonly List<SagaCorrelationKey> _keys = [];
	private readonly List<SagaHistoryRecord> _history = [];
	private readonly List<IIntegrationEvent> _outgoing = [];
	private readonly List<(SagaMetric, string?)> _metrics = [];
	private readonly List<(string, TimeSpan)> _stepDurations = [];
	private readonly Dictionary<string, string?> _metadata;

	private SagaRun(SagaDefinitionCore definition, SagaDecisionInput input, JsonTypeInfo<TData> typeInfo, SagaInstance? original)
	{
		_definition = definition;
		_typeInfo = typeInfo;
		_original = original;
		Input = input;
		Now = input.Now;
		if (original is null)
		{
			Id = Guid.CreateVersion7(input.Now);
			CorrelationId = input.Event.CorrelationId ?? input.Event.EventId.ToString();
			CreatedOn = input.Now;
			DefinitionVersion = definition.Version;
			Status = SagaStatus.Running;
			State = string.Empty;
			Data = new TData();
			_metadata = new Dictionary<string, string?>(StringComparer.Ordinal);
		}
		else
		{
			Id = original.Id;
			CorrelationId = original.CorrelationId;
			CreatedOn = original.CreatedOn;
			DefinitionVersion = original.DefinitionVersion;
			Status = original.Status;
			State = original.CurrentState;
			Active.AddRange(original.ActiveSteps);
			Completed.AddRange(original.CompletedSteps);
			PastPivot = original.PastPivot;
			End = original.End;
			DeadlineOn = original.DeadlineOn;
			CompletedOn = original.CompletedOn;
			Data = JsonSerializer.Deserialize(original.Data, typeInfo) ?? new TData();
			_metadata = new Dictionary<string, string?>(original.Metadata, StringComparer.Ordinal);
		}
	}

	public static SagaRun<TData> Create(SagaDefinitionCore definition, SagaDecisionInput input, JsonTypeInfo<TData> typeInfo) =>
		new(definition, input, typeInfo, original: null) { Changed = true };

	public static SagaRun<TData> Load(SagaDefinitionCore definition, SagaDecisionInput input, JsonTypeInfo<TData> typeInfo) =>
		new(definition, input, typeInfo, input.Instance);

	public SagaDecisionInput Input { get; }
	public Guid Id { get; }
	public string CorrelationId { get; }
	public DateTimeOffset CreatedOn { get; }
	public int DefinitionVersion { get; }
	public SagaStatus Status { get; set; }
	public string State { get; set; }
	public List<SagaActiveStep> Active { get; } = [];
	public List<string> Completed { get; } = [];
	public bool PastPivot { get; set; }
	public SagaEnd? End { get; set; }
	public DateTimeOffset? DeadlineOn { get; set; }
	public DateTimeOffset? CompletedOn { get; set; }
	public bool Changed { get; set; }
	public string Outcome { get; set; } = "ignored";
	public bool IsTerminal => Status is SagaStatus.Completed or SagaStatus.Compensated;

	// ISagaContext<TData>
	public Guid SagaId => Id;
	public string SagaName => _definition.Name;
	public TData Data { get; }
	public IIntegrationEvent Message => Input.Event;
	public DateTimeOffset Now { get; }

	/// <summary>Sends a command, ordered with the saga's other commands (partition key: the saga's id), and records its
	/// id as a correlation key of the instance so that the replies its consumer enqueues come back here.</summary>
	public void Send(IIntegrationEvent command) => Send(command, step: null);

	public void Send(IIntegrationEvent command, string? step)
	{
		ArgumentNullException.ThrowIfNull(command);
		IIntegrationEvent message = command.NotBefore is null && command.PartitionKey is null
			? command.WithPartitionKey(Id.ToString("N", CultureInfo.InvariantCulture))
			: command;
		_outgoing.Add(message);
		AddKey(SagaDefinitionCore.CausationKey(message.EventId), step);
		Changed = true;
	}

	public void Publish(IIntegrationEvent @event)
	{
		ArgumentNullException.ThrowIfNull(@event);
		_outgoing.Add(@event);
		Changed = true;
	}

	public void Schedule(IntegrationEvent message, DateTimeOffset notBefore)
	{
		ArgumentNullException.ThrowIfNull(message);
		_outgoing.Add(message with { NotBefore = notBefore });
		Changed = true;
	}

	public void SetMetadata(string key, string? value)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		if (value is null)
		{
			_ = _metadata.Remove(key);
		}
		else
		{
			_metadata[key] = value;
		}

		Changed = true;
	}

	public void ArmTimeout(string step, Guid token, TimeSpan delay, bool isRetry) =>
		Schedule(new SagaTimeoutElapsed { SagaId = Id, SagaName = _definition.Name, Step = step, Token = token, IsRetry = isRetry }, Now + delay);

	public void AddKey(string key, string? step) => _keys.Add(new SagaCorrelationKey(key, step));

	public void Metric(SagaMetric metric, string? step) => _metrics.Add((metric, step));

	public void StepDuration(string step, TimeSpan duration) => _stepDurations.Add((step, duration));

	public void Record(SagaHistoryKind kind, string? from, string? to, string? step, string? detail) =>
		_history.Add(new SagaHistoryRecord
		{
			SagaId = Id,
			SagaName = _definition.Name,
			Kind = kind,
			FromState = from,
			ToState = to,
			Step = step,
			EventId = Input.Event.EventId,
			EventName = Input.Contract.Name,
			CorrelationId = Input.Event.CorrelationId,
			Detail = detail,
			OccurredOn = Now,
		});

	public void Ignore(string reason)
	{
		Record(SagaHistoryKind.MessageIgnored, State, State, Input.CorrelatedStep, reason);
		Metric(SagaMetric.Ignored, null);
		Outcome = "ignored";
	}

	public SagaDecision Finish(SagaDecisionKind kind, string outcome)
	{
		long version = (_original?.Version ?? 0) + (kind is SagaDecisionKind.Insert or SagaDecisionKind.Update ? 1 : 0);
		SagaInstance instance = new()
		{
			Id = Id,
			Name = _definition.Name,
			DefinitionVersion = DefinitionVersion,
			CorrelationId = CorrelationId,
			Status = Status,
			CurrentState = State,
			ActiveSteps = [.. Active],
			CompletedSteps = [.. Completed],
			PastPivot = PastPivot,
			Data = JsonSerializer.Serialize(Data, _typeInfo),
			Version = version,
			CreatedOn = CreatedOn,
			ModifiedOn = kind is SagaDecisionKind.HistoryOnly ? _original?.ModifiedOn ?? Now : Now,
			CompletedOn = CompletedOn,
			DeadlineOn = DeadlineOn,
			End = End,
			Metadata = _metadata.ToImmutableDictionary(StringComparer.Ordinal),
		};

		return new SagaDecision
		{
			Kind = kind,
			Instance = instance,
			ExpectedVersion = _original?.Version ?? 0,
			Keys = _keys,
			History = _history,
			Outgoing = _outgoing,
			Metrics = _metrics,
			StepDurations = _stepDurations,
			Outcome = outcome,
		};
	}
}
