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

namespace System.Events;

/// <summary>
/// The traces and metrics of Xpandables.Events (<see cref="Name"/>): the spans of appends, relay runs, deliveries,
/// consumers and subscription polls; the outbox and inbox counters, the outbox lag and the outbox rows. Nothing is
/// created or recorded unless a listener asks; a listener that throws is traced and ignored.
/// </summary>
internal static class EventsTelemetry
{
	internal const string Name = "Xpandables.Events";

	internal const string EventNameTag = "xpandables.event.name";

	internal const string ConsumerTag = "xpandables.event.consumer";

	internal const string StatusTag = "xpandables.events.status";

	/// <summary>The widest <c>tracestate</c> the event tables keep (their <c>TraceState</c> column).</summary>
	internal const int MaxTraceStateLength = 256;

	private static readonly string? _version = typeof(EventsTelemetry).Assembly.GetName().Version?.ToString();

	private static long _pendingRows = -1;

	private static long _parkedRows = -1;

	internal static readonly ActivitySource Source = new(Name, _version);

	internal static readonly Meter Meter = new(Name, _version);

	internal static readonly Counter<long> OutboxDelivered = Meter.CreateCounter<long>(
		"xpandables.events.outbox.delivered", "{event}", "Integration events the relay delivered.");

	internal static readonly Counter<long> OutboxFailed = Meter.CreateCounter<long>(
		"xpandables.events.outbox.failed", "{event}", "Failed delivery attempts of integration events.");

	internal static readonly Counter<long> OutboxParked = Meter.CreateCounter<long>(
		"xpandables.events.outbox.parked", "{event}", "Integration events parked after their last failed attempt.");

	internal static readonly Counter<long> InboxCompleted = Meter.CreateCounter<long>(
		"xpandables.events.inbox.completed", "{event}", "Integration events an inbox consumer processed.");

	internal static readonly Counter<long> InboxDuplicates = Meter.CreateCounter<long>(
		"xpandables.events.inbox.duplicates", "{event}", "Integration events an inbox consumer had already processed.");

	internal static readonly Counter<long> InboxSuspended = Meter.CreateCounter<long>(
		"xpandables.events.inbox.suspended", "{event}", "Integration events suspended for a consumer after its last failed attempt.");

	internal static readonly Histogram<double> OutboxLag = Meter.CreateHistogram<double>(
		"xpandables.events.outbox.lag", "s", "Time from an integration event's enqueue to its delivery.");

	internal static readonly ObservableGauge<long> OutboxRows = Meter.CreateObservableGauge<long>(
		"xpandables.events.outbox.rows", ObserveOutboxRows, "{event}",
		"Outbox rows waiting for delivery (status pending) and parked (status parked), as a relay last counted them.");

	/// <summary>Starts the span <c>append {streamName}</c>, or returns <see langword="null"/> when nothing listens.</summary>
	internal static Activity? StartAppend(string streamName, Guid streamId, int count)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		Activity? activity = Start("append " + streamName, ActivityKind.Internal, default, links: null);
		if (activity is { IsAllDataRequested: true })
		{
			activity.SetTag("xpandables.stream.name", streamName);
			activity.SetTag("xpandables.stream.id", streamId.ToString());
			activity.SetTag("xpandables.event.count", count);
		}

		return activity;
	}

	/// <summary>Starts the span <c>relay batch</c> of a relay run that claimed <paramref name="count"/> events.</summary>
	internal static Activity? StartRelayBatch(int count)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		Activity? activity = Start("relay batch", ActivityKind.Internal, default, links: null);
		if (activity is { IsAllDataRequested: true })
		{
			activity.SetTag("xpandables.event.count", count);
		}

		return activity;
	}

	/// <summary>
	/// Starts the producer span <c>publish {eventName}</c> of one delivery: the child of the trace the event was stored
	/// under when it has one (linked to the current relay run), else of the current activity.
	/// </summary>
	internal static Activity? StartPublish(string eventName, Guid eventId, string? traceParent, string? traceState)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		ActivityContext stored = Parse(traceParent, traceState);
		ActivityLink[]? links = stored != default && Activity.Current is { } run ? new[] { new ActivityLink(run.Context) } : null;
		Activity? activity = Start("publish " + eventName, ActivityKind.Producer, stored, links);
		SetMessagingTags(activity, "send", eventName, eventId);
		return activity;
	}

	/// <summary>
	/// Starts the consumer span <c>consume {eventName} {consumer}</c>: the child of the delivered envelope's trace context
	/// when it has one, else of the current activity.
	/// </summary>
	internal static Activity? StartConsume(string eventName, Guid eventId, string consumer, string? traceParent, string? traceState)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		Activity? activity = Start($"consume {eventName} {consumer}", ActivityKind.Consumer, Parse(traceParent, traceState), links: null);
		SetMessagingTags(activity, "process", eventName, eventId);
		if (activity is { IsAllDataRequested: true })
		{
			activity.SetTag("messaging.consumer.group.name", consumer);
			activity.SetTag(ConsumerTag, consumer);
		}

		return activity;
	}

	/// <summary>Starts the span <c>subscription {subscription} poll</c> of a poll that read <paramref name="count"/> events.</summary>
	internal static Activity? StartSubscriptionPoll(string subscription, int count)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		Activity? activity = Start($"subscription {subscription} poll", ActivityKind.Internal, default, links: null);
		if (activity is { IsAllDataRequested: true })
		{
			activity.SetTag("xpandables.subscription.name", subscription);
			activity.SetTag("xpandables.event.count", count);
		}

		return activity;
	}

	/// <summary>Ends a span; <paramref name="failure"/> sets the error status, <c>error.type</c> and an exception event.</summary>
	internal static void Stop(Activity? activity, Exception? failure)
	{
		if (activity is not null)
		{
			End(activity, failure?.GetType().FullName, failure);
		}
	}

	/// <summary>Ends a span that failed without an exception, with <paramref name="errorType"/> as <c>error.type</c>.</summary>
	internal static void StopFailed(Activity? activity, string errorType)
	{
		if (activity is not null)
		{
			End(activity, errorType, failure: null);
		}
	}

	/// <summary>Adds one to <paramref name="counter"/>, tagged <paramref name="tag"/> = <paramref name="value"/>, when it is enabled.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the outcome of what it observes.")]
	internal static void Count(Counter<long> counter, string tag, string value)
	{
		if (!counter.Enabled)
		{
			return;
		}

		try
		{
			counter.Add(1, new KeyValuePair<string, object?>(tag, value));
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when {counter.Name} was counted: {exception}");
		}
	}

	/// <summary>Records the time from an event's enqueue to its delivery, when the histogram is enabled.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the outcome of what it observes.")]
	internal static void RecordLag(string eventName, TimeSpan lag)
	{
		if (!OutboxLag.Enabled)
		{
			return;
		}

		try
		{
			OutboxLag.Record(lag.TotalSeconds, new KeyValuePair<string, object?>(EventNameTag, eventName));
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when the outbox lag was recorded: {exception}");
		}
	}

	/// <summary>Keeps the outbox rows a relay counted, reported by <see cref="OutboxRows"/>.</summary>
	internal static void SetOutboxRows(long pending, long parked)
	{
		Interlocked.Exchange(ref _parkedRows, parked);
		Interlocked.Exchange(ref _pendingRows, pending);
	}

	/// <summary>
	/// The W3C <c>traceparent</c> and <c>tracestate</c> of the current activity, stored with an appended or enqueued
	/// event: none without a W3C activity, and no <c>tracestate</c> wider than <see cref="MaxTraceStateLength"/>.
	/// </summary>
	internal static void CurrentTraceContext(out string? traceParent, out string? traceState)
	{
		if (Activity.Current is not { IdFormat: ActivityIdFormat.W3C } current)
		{
			traceParent = null;
			traceState = null;
			return;
		}

		traceParent = current.Id;
		traceState = current.TraceStateString is { Length: <= MaxTraceStateLength } state ? state : null;
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the outcome of what it observes.")]
	private static Activity? Start(string name, ActivityKind kind, ActivityContext parent, IEnumerable<ActivityLink>? links)
	{
		try
		{
			return Source.StartActivity(name, kind, parent, tags: null, links: links);
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a span started: {exception}");
			return null;
		}
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the outcome of what it observes.")]
	private static void End(Activity activity, string? errorType, Exception? failure)
	{
		try
		{
			if (errorType is not null)
			{
				activity.SetStatus(ActivityStatusCode.Error, errorType);
				activity.SetTag("error.type", errorType);
				if (failure is not null)
				{
					activity.AddException(failure);
				}
			}

			activity.Dispose();
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a span ended: {exception}");
		}
	}

	private static ActivityContext Parse(string? traceParent, string? traceState) =>
		traceParent is not null && ActivityContext.TryParse(traceParent, traceState, isRemote: true, out ActivityContext context)
			? context
			: default;

	private static void SetMessagingTags(Activity? activity, string operation, string eventName, Guid eventId)
	{
		if (activity is not { IsAllDataRequested: true })
		{
			return;
		}

		activity.SetTag("messaging.system", "xpandables");
		activity.SetTag("messaging.operation.type", operation);
		activity.SetTag("messaging.destination.name", eventName);
		activity.SetTag("messaging.message.id", eventId.ToString());
		activity.SetTag(EventNameTag, eventName);
	}

	private static IEnumerable<Measurement<long>> ObserveOutboxRows()
	{
		long pending = Interlocked.Read(ref _pendingRows);
		long parked = Interlocked.Read(ref _parkedRows);
		return pending < 0
			? []
			: new[]
			{
				new Measurement<long>(pending, new KeyValuePair<string, object?>(StatusTag, "pending")),
				new Measurement<long>(parked, new KeyValuePair<string, object?>(StatusTag, "parked")),
			};
	}
}
