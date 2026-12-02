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
using System.Sagas.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace System.Sagas.Tests;

/// <summary>The whole stack on SQLite: the outbox, the relay delivering in process, the inbox, the saga engine and store,
/// and participants that reply through their own outbox.</summary>
public sealed class SagaSqliteTests : IDisposable
{
	private readonly SagaSqliteHost _host = new();

	public void Dispose() => _host.Dispose();

	private static async Task<SagaInstance> InstanceAsync(IServiceProvider provider, Guid orderId)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
		SagaLookup lookup = await store.FindAsync("Test.Order", "k:" + orderId.ToString("N")) ?? throw new InvalidOperationException("no instance");
		return lookup.Instance;
	}

	[Fact]
	public async Task AnOrder_RunsToCompletion_ThroughTheOutboxAndTheInbox()
	{
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();

		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 42m });
		await SagaSqliteHost.RelayAsync(provider);

		SagaInstance instance = await InstanceAsync(provider, orderId);
		Assert.Equal(SagaStatus.Completed, instance.Status);
		Assert.Equal(5L, instance.Version);   // created, then four replies
		Assert.Equal(1, _host.Script.Payments);

		// Each saga is one inbox consumer; every message it handled was completed.
		Assert.Equal(5L, _host.Scalar("""SELECT COUNT(*) FROM "EventInbox" WHERE "Consumer" = 'saga:Test.Order' AND "Status" = 'PROCESSED'"""));
		// The published OrderConfirmed went through the outbox.
		Assert.Equal(1L, _host.Scalar("""SELECT COUNT(*) FROM "EventOutbox" WHERE "EventName" = 'Test.OrderConfirmed'"""));
		// A business key, and one causation key per command.
		Assert.Equal(5L, _host.Scalar("""SELECT COUNT(*) FROM "SagaCorrelation" """));

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IReadOnlyList<SagaHistoryRecord> history = await scope.ServiceProvider.GetRequiredService<ISagaAuditStore>().ReadAsync(instance.Id);
		Assert.Equal(SagaHistoryKind.Created, history[0].Kind);
		Assert.Equal(SagaHistoryKind.Completed, history[^1].Kind);
	}

	[Fact]
	public async Task ARejectedDelivery_RefundsThePayment_AndReleasesTheStock()
	{
		_host.Script.DeliveryRejects = true;
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();

		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 42m });
		await SagaSqliteHost.RelayAsync(provider);

		SagaInstance instance = await InstanceAsync(provider, orderId);
		Assert.Equal(SagaStatus.Compensated, instance.Status);
		Assert.Equal(1, _host.Script.Refunds);
		Assert.Equal(1, _host.Script.Releases);
		Assert.Equal(1L, _host.Scalar("""SELECT COUNT(*) FROM "EventOutbox" WHERE "EventName" = 'Test.OrderCancelled'"""));
	}

	[Fact]
	public async Task ARedeliveredReply_IsADuplicate()
	{
		_host.Script.PaymentSilent = true;
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();
		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 1m });
		await SagaSqliteHost.RelayAsync(provider);
		SagaInstance waiting = await InstanceAsync(provider, orderId);
		Guid commandId = Guid.Parse((string)_host.Scalar("""SELECT "KeyId" FROM "EventOutbox" WHERE "EventName" = 'Test.ProcessPaymentRequested'""")!);

		IIntegrationEventReceiver receiver = provider.GetRequiredService<IIntegrationEventReceiver>();
		var reply = new PaymentSucceeded { OrderId = orderId, PaymentId = Guid.CreateVersion7(), CausationId = commandId.ToString() };
		IntegrationEventEnvelope envelope = Envelope(reply);
		await receiver.ReceiveAsync(envelope);
		await receiver.ReceiveAsync(envelope);   // the broker delivers it again

		SagaInstance instance = await InstanceAsync(provider, orderId);
		Assert.Equal(waiting.Version + 1, instance.Version);
		Assert.Equal("Inventory", instance.CurrentState);
	}

	[Fact]
	public async Task AStaleUpdate_IsAConcurrencyConflict_AndWritesNothing()
	{
		_host.Script.PaymentSilent = true;
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();
		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 1m });
		await SagaSqliteHost.RelayAsync(provider);
		SagaInstance instance = await InstanceAsync(provider, orderId);

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
		SagaConcurrencyException conflict = await Assert.ThrowsAsync<SagaConcurrencyException>(() => store.UpdateAsync(new SagaWrite
		{
			Instance = instance with { CurrentState = "Elsewhere", Version = instance.Version + 1 },
			ExpectedVersion = instance.Version - 1,
		}));

		Assert.Equal(instance.Id, conflict.SagaId);
		Assert.Equal("Payment", (await InstanceAsync(provider, orderId)).CurrentState);
	}

	[Fact]
	public async Task ACancellation_ThroughTheManager_CompensatesTheSaga()
	{
		_host.Script.PaymentSilent = true;
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();
		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 1m });
		await SagaSqliteHost.RelayAsync(provider);
		SagaInstance running = await InstanceAsync(provider, orderId);

		await using (AsyncServiceScope scope = provider.CreateAsyncScope())
		{
			Assert.True(await scope.ServiceProvider.GetRequiredService<ISagaManager>().CancelAsync(running.Id, "fraud suspected", requestedBy: "ops@example"));
			Assert.False(await scope.ServiceProvider.GetRequiredService<ISagaManager>().CancelAsync(Guid.CreateVersion7(), "unknown"));
		}

		await SagaSqliteHost.RelayAsync(provider);

		SagaInstance instance = await InstanceAsync(provider, orderId);
		Assert.Equal(SagaStatus.Compensated, instance.Status);
		Assert.Equal(SagaEndReason.Cancelled, instance.End?.Reason);
		Assert.Equal(1, _host.Script.Refunds);   // the payment in flight is refunded, its outcome being unknown
		await using AsyncServiceScope read = provider.CreateAsyncScope();
		IReadOnlyList<SagaHistoryRecord> history = await read.ServiceProvider.GetRequiredService<ISagaStore>().ReadHistoryAsync(instance.Id);
		Assert.Contains(history, record => record is { Kind: SagaHistoryKind.Cancelled, Detail: "fraud suspected (ops@example)" });
	}

	[Fact]
	public async Task TheStore_AnswersTheMonitoringQueries_AndPurges()
	{
		await using ServiceProvider provider = _host.CreateProvider();
		_host.Script.PaymentSilent = true;
		Guid[] orders = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
		foreach (Guid order in orders)
		{
			await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = order, Total = 1m });
		}

		await SagaSqliteHost.RelayAsync(provider);

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
		IReadOnlyDictionary<SagaStatus, long> counts = await store.CountByStatusAsync("Test.Order");
		Assert.Equal(3L, counts[SagaStatus.Running]);

		List<SagaInstance> page = [];
		await foreach (SagaInstance instance in store.QueryAsync(new SagaQuery { Status = SagaStatus.Running, Take = 2 }))
		{
			page.Add(instance);
		}

		Assert.Equal(2, page.Count);
		Assert.True(page[0].CreatedOn >= page[1].CreatedOn);   // newest first

		SagaVersionCount version = Assert.Single(await store.CountActiveByVersionAsync());
		Assert.Equal(("Test.Order", 1, 3L), (version.Name, version.Version, version.Count));
		Assert.Equal(0L, await store.CountOverdueAsync(DateTimeOffset.UtcNow));
		Assert.Equal(3L, await store.CountOverdueAsync(DateTimeOffset.UtcNow.AddDays(4)));   // their 72-hour deadline

		// Nothing has ended: nothing to purge. Pruning keeps the creation records.
		Assert.Equal(0, await store.PurgeAsync(DateTimeOffset.UtcNow.AddDays(1), 100));
		Assert.True(await store.PruneHistoryAsync(DateTimeOffset.UtcNow.AddDays(1), 1000) > 0);
		Assert.Equal(3L, _host.Scalar("""SELECT COUNT(*) FROM "SagaHistory" """));
	}

	[Fact] // instances created at the same instant: the id breaks the tie, so the pages neither overlap nor miss a row
	public async Task TheStore_PagesInstancesCreatedAtTheSameInstant_ByTheirIdNewestFirst()
	{
		await using ServiceProvider provider = _host.CreateProvider();
		Guid[] ids = [.. Enumerable.Range(1, 6).Select(n => Guid.Parse($"0193b0e4-0000-7000-8000-00000000000{n}"))];
		_ = _host.Scalar(
			"""INSERT INTO "SagaInstance" ("KeyId","Name","DefinitionVersion","CorrelationId","Status","CurrentState","ActiveSteps","CompletedSteps","PastPivot","Data","Metadata","Version","CreatedOn","UpdatedOn") VALUES """
			+ string.Join(", ", ids.Select(id => $"('{id}','Test.Order',1,'c','Running','Payment','[]','[]',0,'{{}}','{{}}',1,'2026-01-01 00:00:00','2026-01-01 00:00:00')")));

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		ISagaStore store = scope.ServiceProvider.GetRequiredService<ISagaStore>();
		List<Guid> read = [];
		for (int skip = 0; skip < ids.Length; skip += 2)
		{
			await foreach (SagaInstance instance in store.QueryAsync(new SagaQuery { Skip = skip, Take = 2 }))
			{
				read.Add(instance.Id);
			}
		}

		Assert.Equal(ids.AsEnumerable().Reverse(), read);
	}

	[Fact]
	public async Task EndedInstances_ArePurgedWithTheirKeysAndHistory()
	{
		await using ServiceProvider provider = _host.CreateProvider();
		var orderId = Guid.CreateVersion7();
		await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = orderId, Total = 1m });
		await SagaSqliteHost.RelayAsync(provider);
		Assert.Equal(SagaStatus.Completed, (await InstanceAsync(provider, orderId)).Status);

		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ISagaStore>().PurgeAsync(DateTimeOffset.UtcNow.AddMinutes(1), 100));

		Assert.Equal(0L, _host.Scalar("""SELECT COUNT(*) FROM "SagaInstance" """));
		Assert.Equal(0L, _host.Scalar("""SELECT COUNT(*) FROM "SagaCorrelation" """));
		Assert.Equal(0L, _host.Scalar("""SELECT COUNT(*) FROM "SagaHistory" """));
	}

	[Fact]
	public async Task TheHealthCheck_ReportsFailedSagas()
	{
		await using ServiceProvider provider = _host.CreateProvider(services => services.AddXSagaHealthCheck());
		SagaHealthCheck check = provider.GetRequiredService<SagaHealthCheck>();
		Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

		_ = _host.Scalar("""
			INSERT INTO "SagaInstance" ("KeyId","Name","DefinitionVersion","CorrelationId","Status","CurrentState","ActiveSteps","CompletedSteps","PastPivot","Data","Metadata","Version","CreatedOn","UpdatedOn")
			VALUES ('0193b0e4-0000-7000-8000-000000000001','Test.Order',1,'c','Failed','Notification','[]','[]',1,'{}','{}',3,'2026-01-01 00:00:00','2026-01-01 00:00:00'),
			       ('0193b0e4-0000-7000-8000-000000000002','Test.Order',9,'c','Running','Payment','[]','[]',0,'{}','{}',1,'2026-01-01 00:00:00','2026-01-01 00:00:00')
			""");

		HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());
		Assert.Equal(HealthStatus.Degraded, result.Status);
		Assert.Equal(1L, result.Data["failedSagas"]);
		Assert.Equal(1L, result.Data["orphanSagas"]);   // version 9 is not registered
	}

	[Fact]
	public async Task WithoutTheSagaJsonContext_TheHostDoesNotStart()
	{
		await using ServiceProvider provider = _host.CreateProvider(withSagaJsonContext: false);

		SagaDefinitionException exception = Assert.Throws<SagaDefinitionException>(() => provider.GetRequiredService<ISagaRegistry>());
		Assert.Contains("SagaJsonContext", exception.Message, StringComparison.Ordinal);
		// The registry's validator is a hosted service: building the hosted services, as the host does at start, fails.
		_ = Assert.Throws<SagaDefinitionException>(() => provider.GetServices<IHostedService>().ToList());
	}

	[Fact]
	public void TheScripts_CanRunTwice()
	{
		using Microsoft.Data.Sqlite.SqliteConnection connection = _host.Open();
		using Microsoft.Data.Sqlite.SqliteCommand create = connection.CreateCommand();
		create.CommandText = Data.SagaTableScriptProviders.Sqlite.GetCreateTablesScript();
		_ = create.ExecuteNonQuery();
		Assert.Equal(0L, _host.Scalar("""SELECT COUNT(*) FROM "SagaInstance" """));
	}

	private static IntegrationEventEnvelope Envelope(PaymentSucceeded reply) => new()
	{
		EventId = reply.EventId,
		EventName = "Test.PaymentSucceeded",
		Payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reply, TestJsonContext.Default.PaymentSucceeded),
		OccurredOn = reply.OccurredOn,
		CausationId = reply.CausationId,
	};
}
