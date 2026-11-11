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
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>H3: a consumer runs under the event's correlation, with the event as the cause, and what it writes carries them.</summary>
public sealed class CorrelationContinuityTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task Relay_TheConsumerRunsUnderTheEventsCorrelation_WithTheEventAsTheCause()
	{
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		var shipped = new SqliteShipped { Reference = "C-1", CorrelationId = "corr-h3" };
		await RelayHost.EnqueueAsync(provider, shipped);

		await RelayHost.RunAsync(provider);

		CorrelationContext context = Assert.Single(provider.GetRequiredService<ShippedProbe.Seen>().Calls).Context;
		Assert.Equal("corr-h3", context.CorrelationId);
		Assert.Equal(shipped.EventId.ToString(), context.CausationId);
	}

	[Fact]
	public async Task Relay_WhatTheConsumerEnqueues_CarriesTheCorrelationAndTheCause()
	{
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		provider.GetRequiredService<ShippedProbe.Seen>().FollowUp = true;
		var shipped = new SqliteShipped { Reference = "C-2", CorrelationId = "corr-follow" };
		await RelayHost.EnqueueAsync(provider, shipped);

		await RelayHost.RunAsync(provider);

		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = "SELECT \"CorrelationId\", \"CausationId\" FROM \"EventOutbox\" WHERE \"EventData\" LIKE '%follow-up%'";
		using SqliteDataReader reader = command.ExecuteReader();
		Assert.True(reader.Read());
		Assert.Equal("corr-follow", reader.GetString(0));
		Assert.Equal(shipped.EventId.ToString(), reader.GetString(1));
	}

	[Fact]
	public async Task Relay_AnEventWithoutCorrelation_IsStillTheCause()
	{
		await using ServiceProvider provider = RelayHost.CreateProvider(_database);
		var shipped = new SqliteShipped { Reference = "C-3" };
		await RelayHost.EnqueueAsync(provider, shipped);

		await RelayHost.RunAsync(provider);

		CorrelationContext context = Assert.Single(provider.GetRequiredService<ShippedProbe.Seen>().Calls).Context;
		Assert.Null(context.CorrelationId);
		Assert.Equal(shipped.EventId.ToString(), context.CausationId);
	}

	[Fact]
	public async Task Subscription_TheCallbackRunsUnderTheEventsCorrelation()
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore store = scope.ServiceProvider.GetRequiredService<IEventStore>();
		ICorrelationContextAccessor accessor = provider.GetRequiredService<ICorrelationContextAccessor>();
		Guid streamId = Guid.CreateVersion7();
		var deposited = new SqliteDeposited { StreamId = streamId, Amount = 1m, CorrelationId = "corr-sub" };
		await store.AppendToStreamAsync(new AppendRequest { StreamId = streamId, Events = [deposited], ExpectedVersion = -1 });
		var seen = new TaskCompletionSource<CorrelationContext>(TaskCreationOptions.RunContinuationsAsynchronously);

		await using (store.SubscribeToAllStreams(new SubscribeToAllStreamsRequest
		{
			Name = $"correlation-{streamId:N}",
			StartFrom = SubscriptionStartFrom.Beginning,
			PollingInterval = TimeSpan.FromMilliseconds(20),
			OnEvent = (envelope, _) =>
			{
				if (envelope.Event.EventId == deposited.EventId)
				{
					seen.TrySetResult(accessor.Current);
				}

				return ValueTask.CompletedTask;
			},
		}))
		{
			CorrelationContext context = await seen.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.Equal("corr-sub", context.CorrelationId);
			Assert.Equal(deposited.EventId.ToString(), context.CausationId);
		}
	}
}
