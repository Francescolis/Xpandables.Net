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
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

// A consumer whose name is longer than the inbox's Consumer column (500).
using LongConsumer = System.Events.Tests.GenericShippedConsumer<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<System.Events.Tests.Pad<int>>>>>>>>>>>>>>>>>>>>>;

namespace System.Events.Tests;

/// <summary>G6: every consumer the receiver runs goes through the inbox, so a redelivery runs only those that did not complete.</summary>
public sealed class IntegrationConsumerInboxTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Redelivery_RunsOnlyTheConsumerThatFailed()
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services => services
			.AddSingleton(runs)
			.AddLogging()
			.AddXEventPublisher()
			.AddXIntegrationEventConsumer<SqliteShipped, NamedShippedConsumer>()
			.AddXIntegrationEventConsumer<SqliteShipped, FlakyShippedConsumer>());
		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		IntegrationEventEnvelope envelope = TestEnvelopes.Serialized(new SqliteShipped { Reference = "redelivered" });

		await Assert.ThrowsAsync<InvalidOperationException>(() => receiver.ReceiveAsync(envelope));
		await _database.ShiftInboxAsync(TimeSpan.FromHours(1));   // the failed receipt's retry is due (on either clock: G.7b moves the inbox to the database's)
		await receiver.ReceiveAsync(envelope);

		Assert.Equal(1, runs.Of("named"));
		Assert.Equal(2, runs.Of("flaky"));
	}

	[Fact]
	public void AConsumerWithoutIInboxConsumer_IsWrappedInTheInbox()
	{
		var services = new ServiceCollection();
		services.AddXIntegrationEventConsumer<SqliteShipped, FlakyShippedConsumer>();

		ServiceDescriptor consumer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<SqliteShipped>));
		Assert.Equal(typeof(InboxEventConsumerBehavior<SqliteShipped, FlakyShippedConsumer>), consumer.ImplementationType);
		Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IIntegrationEventReceiver));
	}

	[Theory] // a hand registration of the same consumer joins the inbox registration, in either order; a factory builds the wrapped consumer
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task AHandRegistration_JoinsTheInboxRegistration(bool handFirst, bool factory)
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			services.AddSingleton(runs).AddLogging().AddXEventPublisher();
			if (handFirst)
			{
				RegisterByHand(services, factory);
			}

			services.AddXIntegrationEventConsumer<SqliteShipped, SourcedShippedConsumer>();
			if (!handFirst)
			{
				RegisterByHand(services, factory);
			}
		});

		await provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "hand" }));

		Assert.Equal(1, runs.Of(factory ? "factory" : "container"));
		Assert.Equal(0, runs.Of(factory ? "container" : "factory"));
		Assert.Single(await InboxConsumersAsync());   // it ran through the inbox
	}

	[Fact] // the default inbox name is per contract: a consumer of an event and of its interface runs both
	public async Task AConsumerOfTwoContracts_RunsBoth()
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services => services
			.AddSingleton(runs)
			.AddLogging()
			.AddXEventPublisher()
			.AddXIntegrationEventConsumer<SqliteShipped, TwoContractsConsumer>()
			.AddXIntegrationEventConsumer<IIntegrationEvent, TwoContractsConsumer>());

		await provider.GetRequiredService<IIntegrationEventReceiver>().ReceiveAsync(TestEnvelopes.Serialized(new SqliteShipped { Reference = "both" }));

		Assert.Equal(1, runs.Of("shipped"));
		Assert.Equal(1, runs.Of("integration"));
		Assert.Equal(2, (await InboxConsumersAsync()).Count);
	}

	[Fact] // G.3 R3: a consumer of an abstract base contract receives the derived event through the inbox, once per event
	public async Task AConsumerOfAnAbstractBaseContract_RunsOnce_WhenTheDerivedEventIsRedelivered()
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services => services
			.AddSingleton(runs)
			.AddLogging()
			.AddXEventPublisher()
			.AddXIntegrationEventConsumer<SqliteParcelEvent, ParcelEventConsumer>());
		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		var lost = new SqliteParcelLost { Reference = "redelivered" };
		var envelope = new IntegrationEventEnvelope
		{
			EventId = lost.EventId,
			EventName = nameof(SqliteParcelLost),
			PartitionKey = lost.PartitionKey,
			Payload = Text.Json.JsonSerializer.SerializeToUtf8Bytes(lost, SqliteEventsJsonContext.Default.SqliteParcelLost),
			OccurredOn = lost.OccurredOn,
		};

		await receiver.ReceiveAsync(envelope);
		await receiver.ReceiveAsync(envelope);   // redelivered, same EventId

		Assert.Equal(1, runs.Of("parcel"));
		Assert.Single(await InboxConsumersAsync());
	}

	[Fact] // the default inbox name has no assembly qualification: it does not change with the assembly version
	public async Task AGenericConsumer_DefaultName_IsAssemblyNeutral()
	{
		string name = Assert.Single(await ConsumeOnceAsync<GenericShippedConsumer<SqliteShipped>>());

		Assert.Equal("System.Events.Tests.GenericShippedConsumer`1[System.Events.Tests.SqliteShipped] -> System.Events.Tests.SqliteShipped", name);
		Assert.DoesNotContain("Version=", name, StringComparison.Ordinal);
	}

	[Fact] // a default name longer than the Consumer column keeps a readable prefix and the SHA-256 of the whole name
	public async Task ALongDefaultName_IsShortenedStably_AndFitsTheColumn()
	{
		string full = $"{typeof(LongConsumer)} -> {typeof(SqliteShipped)}";
		string expected = full[..435] + "#" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full)));

		string name = Assert.Single(await ConsumeOnceAsync<LongConsumer>());

		Assert.True(full.Length > 500, $"the test name is {full.Length} characters long");
		Assert.Equal(expected, name);
		Assert.Equal(500, name.Length);
	}

	[Theory] // G6: AddXEventConsumer alone, for an integration event, registers through the inbox too
	[InlineData(false)]
	[InlineData(true)]
	public async Task AddXEventConsumerAlone_ForAnIntegrationEvent_RunsOncePerEvent(bool factory)
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services =>
		{
			services.AddSingleton(runs).AddXEventPublisher();
			RegisterByHand(services, factory);
		});
		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		IntegrationEventEnvelope envelope = TestEnvelopes.Serialized(new SqliteShipped { Reference = "alone" });

		await receiver.ReceiveAsync(envelope);
		await receiver.ReceiveAsync(envelope);   // redelivered

		Assert.Equal(1, runs.Of(factory ? "factory" : "container"));
		Assert.Single(await InboxConsumersAsync());
	}

	[Fact] // a domain event's consumer is registered directly, as before
	public void AddXEventConsumer_ForADomainEvent_RegistersTheConsumerDirectly()
	{
		var services = new ServiceCollection();
		services.AddXEventConsumer<SqliteDeposited, DepositedConsumer>(factory: null);

		ServiceDescriptor consumer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumer<SqliteDeposited>));
		Assert.Equal(typeof(DepositedConsumer), consumer.ImplementationType);
	}

	[Fact] // the inbox names a consumer by its type: a factory typed as the interface names none
	public void AConsumerTypedAsTheInterface_ForAnIntegrationEvent_IsRefused() =>
		Assert.Throws<InvalidOperationException>(() => new ServiceCollection()
			.AddXEventConsumer<SqliteShipped, IEventConsumer<SqliteShipped>>(_ => new SourcedShippedConsumer(new ConsumerRuns())));

	private static void RegisterByHand(IServiceCollection services, bool factory) =>
		services.AddXEventConsumer<SqliteShipped, SourcedShippedConsumer>(factory
			? provider => new SourcedShippedConsumer(provider.GetRequiredService<ConsumerRuns>()) { Source = "factory" }
			: null);

	// Delivers one event twice to TConsumer alone; the second delivery is a duplicate under the same name (a stable name).
	private async Task<List<string>> ConsumeOnceAsync<TConsumer>()
		where TConsumer : class, IEventConsumer<SqliteShipped>
	{
		var runs = new ConsumerRuns();
		await using ServiceProvider provider = _database.CreateProvider(configure: services => services
			.AddSingleton(runs)
			.AddLogging()
			.AddXEventPublisher()
			.AddXIntegrationEventConsumer<SqliteShipped, TConsumer>());
		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		IntegrationEventEnvelope envelope = TestEnvelopes.Serialized(new SqliteShipped { Reference = "named" });

		await receiver.ReceiveAsync(envelope);
		await receiver.ReceiveAsync(envelope);

		Assert.Equal(1, runs.Of("generic"));
		return await InboxConsumersAsync();
	}

	private async Task<List<string>> InboxConsumersAsync()
	{
		await using SqliteConnection connection = _database.OpenEventDatabase();
		await using SqliteCommand select = connection.CreateCommand();
		select.CommandText = """SELECT "Consumer" FROM "EventInbox" """;
		List<string> consumers = [];
		await using SqliteDataReader reader = await select.ExecuteReaderAsync();
		while (await reader.ReadAsync())
		{
			consumers.Add(reader.GetString(0));
		}

		return consumers;
	}
}

public sealed class SourcedShippedConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>
{
	public string Source { get; init; } = "container";

	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		runs.Add(Source);
		return Task.CompletedTask;
	}
}

public sealed class TwoContractsConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>, IEventConsumer<IIntegrationEvent>
{
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		runs.Add("shipped");
		return Task.CompletedTask;
	}

	public Task ConsumeAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
	{
		runs.Add("integration");
		return Task.CompletedTask;
	}
}

[ExcludeFromRegistration] // its type parameter is not the event: the generator cannot close it (XEC002)
public sealed class GenericShippedConsumer<TPad>(ConsumerRuns runs) : IEventConsumer<SqliteShipped>
{
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		runs.Add("generic");
		return Task.CompletedTask;
	}
}

public sealed class Pad<T>;

public sealed class ParcelEventConsumer(ConsumerRuns runs) : IEventConsumer<SqliteParcelEvent>
{
	public Task ConsumeAsync(SqliteParcelEvent @event, CancellationToken cancellationToken = default)
	{
		runs.Add("parcel");
		return Task.CompletedTask;
	}
}

public sealed class ConsumerRuns
{
	private readonly ConcurrentDictionary<string, int> _runs = new(StringComparer.Ordinal);

	public int Add(string consumer) => _runs.AddOrUpdate(consumer, 1, static (_, count) => count + 1);

	public int Of(string consumer) => _runs.GetValueOrDefault(consumer);
}

public sealed class NamedShippedConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>, IInboxConsumer
{
	public string Consumer => "named";

	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default)
	{
		runs.Add("named");
		return Task.CompletedTask;
	}
}

public sealed class FlakyShippedConsumer(ConsumerRuns runs) : IEventConsumer<SqliteShipped>
{
	// Fails its first run only.
	public Task ConsumeAsync(SqliteShipped @event, CancellationToken cancellationToken = default) =>
		runs.Add("flaky") == 1 ? throw new InvalidOperationException("flaky failed") : Task.CompletedTask;
}

public sealed class DepositedConsumer : IEventConsumer<SqliteDeposited>
{
	public Task ConsumeAsync(SqliteDeposited @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
