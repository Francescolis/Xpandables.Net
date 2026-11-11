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
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace System.Events.Tests;

/// <summary>The tests that attach a listener to <c>Xpandables.Events</c>: they run alone, after the parallel tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EventsTelemetryCollection
{
	public const string Name = "Xpandables.Events telemetry";
}

/// <summary>H1/H2: the spans and the instruments of Xpandables.Events, and nothing when nothing listens.</summary>
[Collection(EventsTelemetryCollection.Name)]
public sealed class EventsTelemetryTests : IDisposable
{
	internal const string EventsSource = "Xpandables.Events";
	internal static readonly ActivitySource Caller = new("Xpandables.Events.Tests.Caller");

	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	internal sealed class Spans : IDisposable
	{
		private readonly ActivityListener _listener;

		public Spans()
		{
			_listener = new ActivityListener
			{
				// By name: a listener reading Caller.Name would run while another class creates its source, before Caller exists.
				ShouldListenTo = source => source.Name == EventsSource || source.Name == "Xpandables.Events.Tests.Caller",
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
				ActivityStopped = Stopped.Enqueue,
			};
			ActivitySource.AddActivityListener(_listener);
		}

		public ConcurrentQueue<Activity> Stopped { get; } = new();

		public IEnumerable<Activity> Named(string name) => Stopped.Where(activity => activity.OperationName == name);

		public void Dispose() => _listener.Dispose();
	}

	internal sealed class Measurements : IDisposable
	{
		private readonly MeterListener _listener = new();

		public Measurements()
		{
			_listener.InstrumentPublished = (instrument, listener) =>
			{
				if (instrument.Meter.Name == EventsSource)
				{
					listener.EnableMeasurementEvents(instrument);
				}
			};
			_listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
			_listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
			_listener.Start();
		}

		public ConcurrentQueue<(string Instrument, double Value, Dictionary<string, object?> Tags)> Recorded { get; } = new();

		public double Sum(string instrument) => Recorded.Where(entry => entry.Instrument == instrument).Sum(entry => entry.Value);

		public int CountOf(string instrument) => Recorded.Count(entry => entry.Instrument == instrument);

		public double Last(string instrument, string status) => Recorded
			.Last(entry => entry.Instrument == instrument && Equals(entry.Tags.GetValueOrDefault("xpandables.events.status"), status))
			.Value;

		public void Observe() => _listener.RecordObservableInstruments();

		public void Dispose() => _listener.Dispose();

		private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
		{
			var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
			foreach (KeyValuePair<string, object?> tag in tags)
			{
				copy[tag.Key] = tag.Value;
			}

			Recorded.Enqueue((instrument.Name, value, copy));
		}
	}

	private delegate void TraceContextReader(out string? traceParent, out string? traceState);

	[Fact]
	public void NothingListening_TheEntryPointsAllocateNothing()
	{
		const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Static;
		Type telemetry = typeof(IEvent).Assembly.GetType("System.Events.EventsTelemetry", throwOnError: true)!;
		T Method<T>(string name) where T : Delegate => telemetry.GetMethod(name, Internal)!.CreateDelegate<T>();

		Func<string, Guid, int, Activity?> append = Method<Func<string, Guid, int, Activity?>>("StartAppend");
		Func<int, Activity?> batch = Method<Func<int, Activity?>>("StartRelayBatch");
		Func<string, Guid, string?, string?, Activity?> publish = Method<Func<string, Guid, string?, string?, Activity?>>("StartPublish");
		Func<string, Guid, string, string?, string?, Activity?> consume = Method<Func<string, Guid, string, string?, string?, Activity?>>("StartConsume");
		Func<string, int, Activity?> poll = Method<Func<string, int, Activity?>>("StartSubscriptionPoll");
		Action<Activity?, Exception?> stop = Method<Action<Activity?, Exception?>>("Stop");
		Action<Counter<long>, string, string> count = Method<Action<Counter<long>, string, string>>("Count");
		Action<string, TimeSpan> lag = Method<Action<string, TimeSpan>>("RecordLag");
		TraceContextReader trace = Method<TraceContextReader>("CurrentTraceContext");
		var delivered = (Counter<long>)telemetry.GetField("OutboxDelivered", Internal)!.GetValue(null)!;
		var failure = new InvalidOperationException("x");
		Guid id = Guid.CreateVersion7();
		const string Parent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

		void Run()
		{
			_ = append("Account", id, 2);
			_ = batch(3);
			_ = publish("Shipped", id, Parent, "k=v");
			_ = consume("Shipped", id, "billing", Parent, "k=v");
			_ = poll("projection", 4);
			stop(null, failure);
			count(delivered, "xpandables.event.name", "Shipped");
			lag("Shipped", TimeSpan.FromSeconds(1));
			trace(out _, out _);
		}

		Run();
		long before = GC.GetAllocatedBytesForCurrentThread();
		Run();

		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[Fact]
	public async Task Append_EmitsOneSpanNamedAfterTheStream()
	{
		using var spans = new Spans();
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Guid streamId = Guid.CreateVersion7();

		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events =
			[
				new SqliteDeposited { StreamId = streamId, StreamName = "Account", Amount = 1m },
				new SqliteDeposited { StreamId = streamId, StreamName = "Account", Amount = 2m },
			],
			ExpectedVersion = -1,
		});

		Activity span = Assert.Single(spans.Named("append Account"));
		Assert.Equal(ActivityKind.Internal, span.Kind);
		Assert.Equal(streamId.ToString(), span.GetTagItem("xpandables.stream.id"));
		Assert.Equal(2, span.GetTagItem("xpandables.event.count"));
		Assert.Equal(ActivityStatusCode.Unset, span.Status);
	}

	[Fact]
	public async Task Append_LosingTheVersion_SetsTheErrorType()
	{
		using var spans = new Spans();
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Guid streamId = Guid.CreateVersion7();

		await Assert.ThrowsAsync<EventStreamConcurrencyException>(() => scope.ServiceProvider.GetRequiredService<IEventStore>()
			.AppendToStreamAsync(new AppendRequest
			{
				StreamId = streamId,
				Events = [new SqliteDeposited { StreamId = streamId, StreamName = "Account", Amount = 1m }],
				ExpectedVersion = 5,
			}));

		Activity span = Assert.Single(spans.Named("append Account"));
		Assert.Equal(ActivityStatusCode.Error, span.Status);
		Assert.Equal(typeof(EventStreamConcurrencyException).FullName, span.GetTagItem("error.type"));
	}

	[Fact]
	public async Task AThrowingListener_DoesNotFailTheAppend()
	{
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == EventsSource,
			Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
			ActivityStarted = _ => throw new InvalidOperationException("listener"),
			ActivityStopped = _ => throw new InvalidOperationException("listener"),
		};
		ActivitySource.AddActivityListener(listener);
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid streamId = Guid.CreateVersion7();

		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [new SqliteDeposited { StreamId = streamId, Amount = 1m }],
			ExpectedVersion = -1,
		});

		Assert.Equal(0, await store.GetStreamVersionAsync(streamId));
	}

	[Fact]
	public async Task Relay_TracesTheBatch_PublishesUnderTheStoredTrace_AndCountsTheDelivery()
	{
		using var spans = new Spans();
		using var meters = new Measurements();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		ActivityTraceId requestTrace;
		ActivitySpanId requestSpan;
		using (Activity request = Caller.StartActivity("request")!)
		{
			requestTrace = request.TraceId;
			requestSpan = request.SpanId;
			await RelayHost.EnqueueAsync(provider, new SqliteShipped { Reference = "R-1" });
		}

		await RelayHost.RunAsync(provider);

		Activity batch = Assert.Single(spans.Named("relay batch"));
		Activity publish = Assert.Single(spans.Named("publish SqliteShipped"));
		Assert.Equal(ActivityKind.Producer, publish.Kind);
		Assert.Equal(requestTrace, publish.TraceId);
		Assert.Equal(requestSpan, publish.ParentSpanId);
		Assert.Contains(publish.Links, link => link.Context.SpanId == batch.SpanId);
		Assert.Equal("SqliteShipped", publish.GetTagItem("messaging.destination.name"));
		Assert.Equal(1, meters.Sum("xpandables.events.outbox.delivered"));
		Assert.Equal(1, meters.CountOf("xpandables.events.outbox.lag"));
	}

	[Fact]
	public async Task Relay_FailedDelivery_CountsTheFailureAndTheParking()
	{
		using var spans = new Spans();
		using var meters = new Measurements();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database,
			services => services.Configure<SchedulerOptions>(options => options.MaxSchedulerRetries = 1));
		provider.GetRequiredService<ShippedProbe.Seen>().Fail = true;
		await RelayHost.EnqueueAsync(provider, new SqliteShipped { Reference = "F-1" });

		await RelayHost.RunAsync(provider);

		Assert.Equal(ActivityStatusCode.Error, Assert.Single(spans.Named("publish SqliteShipped")).Status);
		Assert.Equal(1, meters.Sum("xpandables.events.outbox.failed"));
		Assert.Equal(1, meters.Sum("xpandables.events.outbox.parked"));
		Assert.Equal(0, meters.Sum("xpandables.events.outbox.delivered"));
	}

	[Fact]
	public async Task Relay_WhileObserved_CountsThePendingAndParkedRows()
	{
		using var meters = new Measurements();
		var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
		await using ServiceProvider provider = RelayHost.CreateProvider(_database, services => services
			.AddSingleton<TimeProvider>(clock)
			.Configure<SchedulerOptions>(options => options.MaxSchedulerRetries = 1));
		provider.GetRequiredService<ShippedProbe.Seen>().Fail = true;
		DateTimeOffset later = clock.GetUtcNow().AddDays(1);
		await RelayHost.EnqueueAsync(provider,
			new SqliteShipped { Reference = "G-1" },
			new SqliteShipped { Reference = "G-2", NotBefore = later },
			new SqliteShipped { Reference = "G-3", NotBefore = later });

		await RelayHost.RunAsync(provider);          // counts 3 pending, then parks G-1
		clock.Advance(TimeSpan.FromSeconds(31));
		await RelayHost.RunAsync(provider);          // counts again: 2 pending, 1 parked
		meters.Observe();

		Assert.Equal(2, meters.Last("xpandables.events.outbox.rows", "pending"));
		Assert.Equal(1, meters.Last("xpandables.events.outbox.rows", "parked"));
	}

	private static IntegrationEventEnvelope Envelope(SqliteShipped shipped, string? traceParent = null, string? traceState = null) => new()
	{
		EventId = shipped.EventId,
		EventName = nameof(SqliteShipped),
		EventVersion = 1,
		CorrelationId = shipped.CorrelationId,
		CausationId = shipped.CausationId,
		TraceParent = traceParent,
		TraceState = traceState,
		Payload = JsonSerializer.SerializeToUtf8Bytes(shipped, SqliteEventsJsonContext.Default.SqliteShipped),
		OccurredOn = DateTime.UtcNow,
	};

	[Fact]
	public async Task Receiver_EnvelopeFromABroker_ConsumeSpanIsTheChildOfItsTraceParent()
	{
		using var spans = new Spans();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		var shipped = new SqliteShipped { Reference = "B-1" };

		using (Activity unrelated = Caller.StartActivity("unrelated")!)
		{
			await scope.ServiceProvider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(
				Envelope(shipped, "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", "vendor=two"), CancellationToken.None);
		}

		Activity consume = Assert.Single(spans.Named("consume SqliteShipped shipped-probe"));
		Assert.Equal(ActivityKind.Consumer, consume.Kind);
		Assert.Equal("0af7651916cd43dd8448eb211c80319c", consume.TraceId.ToHexString());
		Assert.Equal("b7ad6b7169203331", consume.ParentSpanId.ToHexString());
		Assert.Equal("vendor=two", consume.TraceStateString);
		Assert.Equal("shipped-probe", consume.GetTagItem("messaging.consumer.group.name"));
	}

	[Fact]
	public async Task Relay_ConsumeSpan_IsTheChildOfThePublishSpan()
	{
		using var spans = new Spans();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		await RelayHost.EnqueueAsync(provider, new SqliteShipped { Reference = "P-1" });

		await RelayHost.RunAsync(provider);

		Activity publish = Assert.Single(spans.Named("publish SqliteShipped"));
		Activity consume = Assert.Single(spans.Named("consume SqliteShipped shipped-probe"));
		Assert.Equal(publish.TraceId, consume.TraceId);
		Assert.Equal(publish.SpanId, consume.ParentSpanId);
	}

	[Fact]
	public async Task Inbox_CountsTheCompletionAndTheDuplicate()
	{
		using var meters = new Measurements();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		var shipped = new SqliteShipped { Reference = "D-1" };

		for (int delivery = 0; delivery < 2; delivery++)
		{
			await using AsyncServiceScope scope = provider.CreateAsyncScope();
			await scope.ServiceProvider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(Envelope(shipped), CancellationToken.None);
		}

		Assert.Equal(1, meters.Sum("xpandables.events.inbox.completed"));
		Assert.Equal(1, meters.Sum("xpandables.events.inbox.duplicates"));
		Assert.All(meters.Recorded.Where(entry => entry.Instrument.StartsWith("xpandables.events.inbox.", StringComparison.Ordinal)),
			entry => Assert.Equal("shipped-probe", entry.Tags["xpandables.event.consumer"]));
	}

	[Fact]
	public async Task Inbox_CountsTheSuspension()
	{
		using var meters = new Measurements();
		await using ServiceProvider provider = RelayHost.CreateProvider(_database,
			services => services.Configure<InboxOptions>(options => options.MaxAttempts = 1));
		provider.GetRequiredService<ShippedProbe.Seen>().Fail = true;
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		_ = await Record.ExceptionAsync(() => scope.ServiceProvider.GetRequiredService<IIntegrationEventReceiver>()
			.ReceiveAsync(Envelope(new SqliteShipped { Reference = "S-1" }), CancellationToken.None));

		Assert.Equal(1, meters.Sum("xpandables.events.inbox.suspended"));
	}

	[Fact]
	public async Task Subscription_APollThatDelivers_IsOneSpanNamedAfterTheSubscription()
	{
		using var spans = new Spans();
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid streamId = Guid.CreateVersion7();
		await store.AppendToStreamAsync(new AppendRequest
		{
			StreamId = streamId,
			Events = [new SqliteDeposited { StreamId = streamId, Amount = 1m }],
			ExpectedVersion = -1,
		});
		var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		string name = $"traced-{streamId:N}";

		await using (store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = name,
			StartFrom = SubscriptionStartFrom.Beginning,
			PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = (envelope, _) =>
			{
				if (envelope.Event.StreamId == streamId)
				{
					delivered.TrySetResult();
				}

				return ValueTask.CompletedTask;
			},
		}))
		{
			await delivered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		}

		Activity poll = Assert.Single(spans.Named($"subscription {name} poll"));
		Assert.Equal(name, poll.GetTagItem("xpandables.subscription.name"));
		Assert.True((int)poll.GetTagItem("xpandables.event.count")! >= 1);
	}
}
