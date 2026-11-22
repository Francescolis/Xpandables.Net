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
using System.Events.IntegrationEvents;

namespace System.Sagas;

internal sealed class StepModel<TData>(string name, string stage)
	where TData : class, new()
{
	public string Name { get; } = name;
	public string Stage { get; } = stage;
	public Func<TData, IntegrationEvent>? Command { get; set; }
	public Dictionary<Type, Action<TData, object>?> Successes { get; } = [];
	public Dictionary<Type, Func<object, SagaFailure>> Failures { get; } = [];
	public HashSet<Type> Progress { get; } = [];
	public TimeSpan? Timeout { get; set; }
	public SagaRetryPolicy Retry { get; set; } = SagaRetryPolicy.None;
	public Func<TData, IntegrationEvent>? Compensation { get; set; }
	public Type? CompensationConfirmation { get; set; }
	public bool IsPivot { get; set; }
	public bool IsRetriable { get; set; }
	public List<Func<TData, IIntegrationEvent>> Publishes { get; } = [];
}

internal sealed class StageModel<TData>(string name, bool isParallel)
	where TData : class, new()
{
	public string Name { get; } = name;
	public bool IsParallel { get; } = isParallel;
	public List<StepModel<TData>> Steps { get; } = [];
}

internal enum TransitionKind
{
	Stay,
	To,
	Complete,
	Compensate,
}

internal sealed class TransitionModel<TData>(string state, Type @event)
	where TData : class, new()
{
	public string State { get; } = state;
	public Type Event { get; } = @event;
	public Func<TData, object, bool>? Guard { get; set; }
	public List<Action<ISagaContext<TData>, object>> Actions { get; } = [];
	public TransitionKind Kind { get; set; } = TransitionKind.Stay;
	public string? Target { get; set; }
	public Func<object, string>? Reason { get; set; }
}

internal sealed class StartModel<TData>(Type @event, Func<object, string> key, Action<ISagaContext<TData>, object>? start)
	where TData : class, new()
{
	public Type Event { get; } = @event;
	public Func<object, string> Key { get; } = key;
	public Action<ISagaContext<TData>, object>? Start { get; } = start;
}
