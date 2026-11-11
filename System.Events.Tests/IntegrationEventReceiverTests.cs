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
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>G5: the in-process receiver reads the envelope with the outbox's converter and runs every consumer of the event.</summary>
public sealed class IntegrationEventReceiverTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Receive_ReadsThePayload_AndRunsTheConsumers()
	{
		var log = new ReceiverLog();
		await using ServiceProvider provider = Provider(log);

		await provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "R-1" }));

		Assert.Equal(["first R-1", "second R-1"], log.Entries);
	}

	[Fact] // G6: a failing consumer does not keep the others from running; its failure is rethrown as it is
	public async Task Receive_AFailingConsumer_TheOthersStillRun_AndItsFailureIsThrown()
	{
		var log = new ReceiverLog { FailFirst = true };
		await using ServiceProvider provider = Provider(log);

		InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "R-2" })));

		Assert.Equal("first failed", failure.Message);
		Assert.Equal(["second R-2"], log.Entries);
	}

	[Fact]
	public async Task Receive_SeveralFailures_AreThrownTogether()
	{
		var log = new ReceiverLog { FailFirst = true, FailSecond = true };
		await using ServiceProvider provider = Provider(log);

		AggregateException failure = await Assert.ThrowsAsync<AggregateException>(() =>
			provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "R-3" })));

		Assert.Equal(2, failure.InnerExceptions.Count);
	}

	[Fact] // review minor: an envelope naming a domain event is refused with its name and id, not a bare cast failure
	public async Task Receive_AnEnvelopeNamingADomainEvent_IsRefusedWithItsNameAndId()
	{
		await using ServiceProvider provider = Provider(new ReceiverLog());
		var deposited = new SqliteDeposited { StreamId = Guid.NewGuid(), Amount = 1m };
		SerializedEvent serialized = provider.GetRequiredService<EventSerializer>().Serialize(deposited);
		var envelope = new IntegrationEventEnvelope
		{
			EventId = deposited.EventId,
			EventName = serialized.Name,
			EventVersion = serialized.Version,
			Payload = Text.Encoding.UTF8.GetBytes(serialized.Data),
			OccurredOn = deposited.OccurredOn,
		};

		InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(envelope));

		Assert.Contains(serialized.Name, refused.Message, StringComparison.Ordinal);
		Assert.Contains(deposited.EventId.ToString(), refused.Message, StringComparison.Ordinal);
	}

	[Fact] // review minor: once the caller cancelled, no further consumer runs
	public async Task Receive_Cancelled_RunsNoFurtherConsumer()
	{
		var log = new ReceiverLog();
		await using ServiceProvider provider = Provider(log);
		using var cancelled = new CancellationTokenSource();
		await cancelled.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "R-5" }), cancelled.Token));

		Assert.Empty(log.Entries);
	}

	[Fact] // G7: consumers that only deferred the event report the deferral with the latest retry time
	public async Task Receive_OnlyDeferrals_ThrowsTheLatestDeferral()
	{
		var early = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
		var log = new ReceiverLog { DeferFirstUntil = early, DeferSecondUntil = early.AddMinutes(5) };
		await using ServiceProvider provider = Provider(log);

		InboxEventDeferredException deferred = await Assert.ThrowsAsync<InboxEventDeferredException>(() =>
			provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "R-4" })));

		Assert.Equal(early.AddMinutes(5), deferred.RetryAfter);
	}

	[Fact] // G5: a bus is for the relay only; publishing stays in process
	public async Task AddXEventBus_DoesNotTakeOverTheInProcessPublisher()
	{
		var services = new ServiceCollection();
		services.AddXEventPublisher();
		services.AddXEventBus<CountingBus>();
		await using ServiceProvider provider = services.BuildServiceProvider();

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new SqliteShipped { Reference = "in process" });

		Assert.IsType<EventPublisherSubscriber>(provider.GetRequiredService<IEventPublisher>());
		Assert.Equal(0, ((CountingBus)provider.GetRequiredService<IEventBus>()).Published);
	}

	private ServiceProvider Provider(ReceiverLog log) => _database.CreateProvider(configure: services =>
	{
		services.AddSingleton(log);
		services.AddXEventPublisher();
		services.AddXIntegrationEventReceiver();
		services.AddXEventConsumer<SqliteShipped, FirstShippedConsumer>(factory: null);
		services.AddXEventConsumer<SqliteShipped, SecondShippedConsumer>(factory: null);
	});

	private sealed class CountingBus : IEventBus
	{
		private int _published;

		public int Published => Volatile.Read(ref _published);

		public Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _published);
			return Task.CompletedTask;
		}
	}
}

public sealed class ReceiverLog
{
	private readonly List<string> _entries = [];

	public bool FailFirst { get; init; }

	public bool FailSecond { get; init; }

	public DateTime? DeferFirstUntil { get; init; }

	public DateTime? DeferSecondUntil { get; init; }

	public IReadOnlyList<string> Entries
	{
		get
		{
			lock (_entries)
			{
				return [.. _entries];
			}
		}
	}

	public void Add(string entry)
	{
		lock (_entries)
		{
			_entries.Add(entry);
		}
	}
}

public sealed class FirstShippedConsumer(ReceiverLog log) : IEventConsumer<SqliteShipped>
{
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		if (log.FailFirst)
		{
			throw new InvalidOperationException("first failed");
		}

		if (log.DeferFirstUntil is { } until)
		{
			throw new InboxEventDeferredException(@event.EventId, "first", EventStatus.ONERROR, until);
		}

		log.Add($"first {@event.Reference}");
		return Task.CompletedTask;
	}
}

public sealed class SecondShippedConsumer(ReceiverLog log) : IEventConsumer<SqliteShipped>
{
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		if (log.FailSecond)
		{
			throw new InvalidOperationException("second failed");
		}

		if (log.DeferSecondUntil is { } until)
		{
			throw new InboxEventDeferredException(@event.EventId, "second", EventStatus.PROCESSING, until);
		}

		log.Add($"second {@event.Reference}");
		return Task.CompletedTask;
	}
}
