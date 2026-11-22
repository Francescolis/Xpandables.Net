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
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace System.Sagas;

/// <summary>
/// The traces and metrics of Xpandables.Sagas (<see cref="Name"/>): one span per message a saga handles, the lifecycle
/// and step counters, the durations, and the instances by status. Nothing is created or recorded unless a listener asks.
/// </summary>
internal static class SagasTelemetry
{
	internal const string Name = "Xpandables.Sagas";
	internal const string SagaNameTag = "xpandables.saga.name";
	internal const string StepTag = "xpandables.saga.step";
	internal const string StatusTag = "xpandables.saga.status";
	internal const string EndTag = "xpandables.saga.end";

	private static readonly string? _version = typeof(SagasTelemetry).Assembly.GetName().Version?.ToString();
	private static IReadOnlyDictionary<SagaStatus, long> _counts = new Dictionary<SagaStatus, long>();
	private static long _overdue;
	private static long _orphans;
	private static long _observedTicks;

	internal static readonly ActivitySource Source = new(Name, _version);
	internal static readonly Meter Meter = new(Name, _version);

	internal static readonly Counter<long> Started = Meter.CreateCounter<long>("xpandables.sagas.started", "{saga}", "Saga instances started.");
	internal static readonly Counter<long> Completed = Meter.CreateCounter<long>("xpandables.sagas.completed", "{saga}", "Saga instances completed.");
	internal static readonly Counter<long> Compensated = Meter.CreateCounter<long>("xpandables.sagas.compensated", "{saga}", "Saga instances compensated.");
	internal static readonly Counter<long> Failed = Meter.CreateCounter<long>("xpandables.sagas.failed", "{saga}", "Saga instances that need an operator.");
	internal static readonly Counter<long> TimedOut = Meter.CreateCounter<long>("xpandables.sagas.timed_out", "{saga}", "Saga instances whose deadline elapsed.");
	internal static readonly Counter<long> StepsCompleted = Meter.CreateCounter<long>("xpandables.sagas.steps.completed", "{step}", "Saga steps completed.");
	internal static readonly Counter<long> StepsFailed = Meter.CreateCounter<long>("xpandables.sagas.steps.failed", "{step}", "Saga steps failed with no retry left.");
	internal static readonly Counter<long> StepsRetried = Meter.CreateCounter<long>("xpandables.sagas.steps.retried", "{step}", "Saga step retries scheduled.");
	internal static readonly Counter<long> StepsCompensated = Meter.CreateCounter<long>("xpandables.sagas.steps.compensated", "{step}", "Saga step compensations sent.");
	internal static readonly Counter<long> MessagesIgnored = Meter.CreateCounter<long>("xpandables.sagas.messages.ignored", "{message}", "Messages a saga ignored (unexpected, late, for an ended instance).");
	internal static readonly Counter<long> ConcurrencyConflicts = Meter.CreateCounter<long>("xpandables.sagas.concurrency_conflicts", "{conflict}", "Messages retried because another message changed the instance first.");
	internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("xpandables.sagas.duration", "s", "Time from a saga's start to its terminal status.");
	internal static readonly Histogram<double> StepDuration = Meter.CreateHistogram<double>("xpandables.sagas.step.duration", "s", "Time from a step's command to its success reply.");
	internal static readonly ObservableGauge<long> Instances = Meter.CreateObservableGauge(
		"xpandables.sagas.instances", ObserveInstances, "{saga}", "Saga instances by status, as last counted (at most every 30 s while observed).");

	internal static readonly ObservableGauge<long> Overdue = Meter.CreateObservableGauge(
		"xpandables.sagas.overdue", () => Observe(ref _overdue), "{saga}",
		"Running or compensating instances past their deadline plus a grace (their deadline message did not apply), as last counted.");
	internal static readonly ObservableGauge<long> Orphans = Meter.CreateObservableGauge(
		"xpandables.sagas.orphans", () => Observe(ref _orphans), "{saga}",
		"Instances not ended whose definition version is not registered, as last counted.");

	/// <summary>Gets whether the instances gauge was read in the last minute: the counts are refreshed only then.</summary>
	internal static bool IsInstancesGaugeObserved(TimeProvider clock) =>
		clock.GetUtcNow().UtcTicks - Interlocked.Read(ref _observedTicks) < TimeSpan.TicksPerMinute;

	internal static void ReportCounts(IReadOnlyDictionary<SagaStatus, long> counts) => Volatile.Write(ref _counts, counts);

	internal static void ReportAttention(long overdue, long orphans)
	{
		Interlocked.Exchange(ref _overdue, overdue);
		Interlocked.Exchange(ref _orphans, orphans);
	}

	private static long Observe(ref long value)
	{
		Interlocked.Exchange(ref _observedTicks, DateTimeOffset.UtcNow.UtcTicks);
		return Interlocked.Read(ref value);
	}

	private static IEnumerable<Measurement<long>> ObserveInstances()
	{
		Interlocked.Exchange(ref _observedTicks, DateTimeOffset.UtcNow.UtcTicks);
		IReadOnlyDictionary<SagaStatus, long> counts = Volatile.Read(ref _counts);
		foreach (SagaStatus status in Enum.GetValues<SagaStatus>())
		{
			yield return new Measurement<long>(counts.TryGetValue(status, out long count) ? count : 0, new KeyValuePair<string, object?>(StatusTag, Status(status)));
		}
	}

	internal static string Status(SagaStatus status) => status switch
	{
		SagaStatus.Running => "running",
		SagaStatus.Compensating => "compensating",
		SagaStatus.Completed => "completed",
		SagaStatus.Compensated => "compensated",
		_ => "failed",
	};

	/// <summary>Starts the span <c>saga {sagaName} {eventName}</c>, or returns <see langword="null"/> when nothing listens.</summary>
	internal static Activity? StartHandle(string sagaName, string eventName)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		Activity? activity = Source.StartActivity("saga " + sagaName + " " + eventName, ActivityKind.Internal);
		if (activity is { IsAllDataRequested: true })
		{
			activity.SetTag(SagaNameTag, sagaName);
			activity.SetTag("xpandables.event.name", eventName);
		}

		return activity;
	}

	internal static void Complete(Activity? activity, SagaDecision decision)
	{
		if (activity is not { IsAllDataRequested: true })
		{
			return;
		}

		if (decision.Instance is { } instance)
		{
			activity.SetTag("xpandables.saga.id", instance.Id.ToString());
			activity.SetTag("xpandables.saga.state.to", instance.CurrentState);
			activity.SetTag(StatusTag, Status(instance.Status));
		}

		activity.SetTag("xpandables.saga.outcome", decision.Outcome);
	}

	internal static void Fail(Activity? activity, Exception exception)
	{
		if (activity is null)
		{
			return;
		}

		activity.SetStatus(ActivityStatusCode.Error, exception.Message);
		activity.AddException(exception);
	}

	/// <summary>Records the metrics of a committed decision.</summary>
	internal static void Record(string sagaName, SagaDecision decision)
	{
		var saga = new KeyValuePair<string, object?>(SagaNameTag, sagaName);
		foreach ((SagaMetric metric, string? step) in decision.Metrics)
		{
			var stepTag = new KeyValuePair<string, object?>(StepTag, step);
			switch (metric)
			{
				case SagaMetric.Started:
					Started.Add(1, saga);
					break;
				case SagaMetric.Completed:
					Completed.Add(1, saga);
					RecordDuration(decision, saga, "completed");
					break;
				case SagaMetric.Compensated:
					Compensated.Add(1, saga);
					RecordDuration(decision, saga, "compensated");
					break;
				case SagaMetric.Failed:
					Failed.Add(1, saga);
					break;
				case SagaMetric.TimedOut:
					TimedOut.Add(1, saga);
					break;
				case SagaMetric.StepCompleted:
					StepsCompleted.Add(1, saga, stepTag);
					break;
				case SagaMetric.StepFailed:
					StepsFailed.Add(1, saga, stepTag);
					break;
				case SagaMetric.StepRetried:
					StepsRetried.Add(1, saga, stepTag);
					break;
				case SagaMetric.StepCompensated:
					StepsCompensated.Add(1, saga, stepTag);
					break;
				default:
					MessagesIgnored.Add(1, saga);
					break;
			}
		}

		foreach ((string step, TimeSpan duration) in decision.StepDurations)
		{
			StepDuration.Record(duration.TotalSeconds, saga, new KeyValuePair<string, object?>(StepTag, step));
		}
	}

	private static void RecordDuration(SagaDecision decision, KeyValuePair<string, object?> saga, string end)
	{
		if (decision.Instance is { CompletedOn: { } completedOn } instance)
		{
			Duration.Record((completedOn - instance.CreatedOn).TotalSeconds, saga, new KeyValuePair<string, object?>(EndTag, end));
		}
	}
}
