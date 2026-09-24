using System.Collections.Concurrent;
using System.Data;
using System.Events.Data.Scripts;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.InboxTestModel;

namespace System.Events.Tests;

/// <summary>
/// The inbox against a real PostgreSQL table.
/// <list type="bullet">
/// <item>The primary key was <c>KeyId</c> alone: a second consumer of the same event violated it and was
/// never run.</item>
/// <item>An entry left in PROCESSING by a crashed worker was reported as "processing" forever, and the
/// decorator acknowledged the delivery: the event was marked processed without the consumer running.</item>
/// <item>Two redeliveries retrying the same failed entry were both accepted, running the consumer twice.</item>
/// <item>Completion and failure ignored the claim, so a worker whose lease had expired overwrote the state
/// of the worker that took over.</item>
/// <item>The decorator was applied only to consumers registered before it.</item>
/// </list>
/// </summary>
public abstract class InboxTests<TDatabase>(TDatabase database) : IAsyncLifetime
	where TDatabase : EventStoreDatabase
{
	private ServiceProvider _services = null!;

	public Task InitializeAsync()
	{
		_services = database.CreateServices(typeof(InboxTestModel));
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() => await _services.DisposeAsync();

	[Fact]
	public async Task Two_Consumers_Of_The_Same_Event_Should_Both_Be_Accepted()
	{
		var @event = NewEvent();

		InboxReceiveResult first = await ReceiveAsync(@event, "billing");
		InboxReceiveResult second = await ReceiveAsync(@event, "notifications");

		Assert.Equal(EventStatus.ACCEPTED, first.Status);
		Assert.Equal(EventStatus.ACCEPTED, second.Status);
		Assert.Equal(2L, await CountEntriesAsync(@event.EventId));
	}

	[Fact]
	public async Task An_Expired_Claim_Should_Be_Taken_Over_As_A_New_Attempt()
	{
		var @event = NewEvent();
		InboxReceiveResult crashed = await ReceiveAsync(@event, "billing", TimeSpan.FromMilliseconds(1));
		await Task.Delay(50);

		InboxReceiveResult takeover = await ReceiveAsync(@event, "billing");

		Assert.Equal(EventStatus.ACCEPTED, takeover.Status);
		Assert.NotEqual(crashed.ClaimId, takeover.ClaimId);
		Assert.Equal(1, await database.ScalarAsync<int>($"""SELECT "AttemptCount" FROM {database.Table("EventInbox")} WHERE {database.KeyEquals("KeyId", @event.EventId)}"""));
	}

	[Fact]
	public async Task A_Live_Claim_Should_Defer_The_Delivery_Instead_Of_Acknowledging_It()
	{
		var @event = NewEvent();
		await ReceiveAsync(@event, "billing");

		InboxReceiveResult concurrent = await ReceiveAsync(@event, "billing");
		Assert.Equal(EventStatus.PROCESSING, concurrent.Status);

		var consumer = new CountingConsumer("billing");
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		var behavior = new InboxEventConsumerBehavior<LedgerCredited, CountingConsumer>(
			consumer,
			scope.ServiceProvider.GetRequiredService<IInboxStore>(),
			Microsoft.Extensions.Logging.Abstractions.NullLogger<InboxEventConsumerBehavior<LedgerCredited, CountingConsumer>>.Instance);

		await Assert.ThrowsAsync<EventDeferredException>(() => behavior.ConsumeAsync(@event));
		Assert.Equal(0, consumer.Calls);
	}

	[Fact]
	public async Task Concurrent_Retries_Of_A_Failed_Entry_Should_Accept_Exactly_One()
	{
		var @event = NewEvent();
		InboxReceiveResult received = await ReceiveAsync(@event, "billing");
		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IInboxStore>().FailAsync(
				CancellationToken.None,
				new FailedInboxEvent(@event.EventId, "billing", "boom") { ClaimId = received.ClaimId });
		}

		await database.ExecuteAsync($"""UPDATE {database.Table("EventInbox")} SET "NextAttemptOn" = {database.OneMinuteAgo} WHERE {database.KeyEquals("KeyId", @event.EventId)}""");

		var results = new ConcurrentBag<EventStatus>();
		await Parallel.ForAsync(0, 8, async (_, _) => results.Add((await ReceiveAsync(@event, "billing")).Status));

		Assert.Equal(1, results.Count(status => status == EventStatus.ACCEPTED));
		Assert.Equal(7, results.Count(status => status == EventStatus.PROCESSING));
	}

	[Fact]
	public async Task A_Worker_Whose_Claim_Was_Taken_Over_Should_Not_Overwrite_The_New_Holder()
	{
		var @event = NewEvent();
		InboxReceiveResult stale = await ReceiveAsync(@event, "billing", TimeSpan.FromMilliseconds(1));
		await Task.Delay(50);
		InboxReceiveResult current = await ReceiveAsync(@event, "billing");

		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IInboxStore inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();

		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(@event.EventId, "billing") { ClaimId = stale.ClaimId });
		Assert.Equal("PROCESSING", await StatusAsync(@event.EventId));

		await inbox.CompleteAsync(CancellationToken.None, new CompletedInboxEvent(@event.EventId, "billing") { ClaimId = current.ClaimId });
		Assert.Equal("PROCESSED", await StatusAsync(@event.EventId));

		await inbox.FailAsync(CancellationToken.None, new FailedInboxEvent(@event.EventId, "billing", "late failure") { ClaimId = stale.ClaimId });
		Assert.Equal("PROCESSED", await StatusAsync(@event.EventId));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Inbox_Should_Apply_Whatever_The_Registration_Order(bool inboxFirst)
	{
		var consumer = new CountingConsumer("ledger-projection");
		await using ServiceProvider services = database.CreateServices(typeof(InboxTestModel), collection =>
		{
			if (inboxFirst)
			{
				collection.AddXEventConsumerInboxBehavior();
			}

			collection.AddXEventConsumer<LedgerCredited, CountingConsumer>(_ => consumer);

			if (!inboxFirst)
			{
				collection.AddXEventConsumerInboxBehavior();
			}
		});

		var @event = NewEvent();
		for (int delivery = 0; delivery < 2; delivery++)
		{
			await using AsyncServiceScope scope = services.CreateAsyncScope();
			using IDisposable ambient = RequestScopeAccessor.BeginScope(scope.ServiceProvider);
			await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(@event);
		}

		Assert.Equal(1, consumer.Calls);
		Assert.Equal("PROCESSED", await StatusAsync(@event.EventId, "ledger-projection"));
	}

	[Fact]
	public async Task Schema_Script_Should_Upgrade_A_10_0_Inbox_Key_And_Stay_Idempotent()
	{
		switch (database.Dialect)
		{
			case SqlDialect.PostgreSql:
				await database.ExecuteAsync("""
					DROP SCHEMA IF EXISTS "legacy_inbox" CASCADE;
					CREATE SCHEMA "legacy_inbox";
					CREATE TABLE "legacy_inbox"."EventInbox" ("KeyId" UUID NOT NULL PRIMARY KEY, "ErrorMessage" TEXT NULL,
					    "AttemptCount" INTEGER NOT NULL DEFAULT 0, "NextAttemptOn" TIMESTAMP NULL, "ClaimId" UUID NULL,
					    "Consumer" VARCHAR(256) NOT NULL, "Status" VARCHAR(255) NOT NULL, "CausationId" VARCHAR(64) NULL,
					    "CorrelationId" VARCHAR(64) NULL, "CreatedOn" TIMESTAMP NOT NULL, "UpdatedOn" TIMESTAMP NULL,
					    "DeletedOn" TIMESTAMP NULL, "EventName" VARCHAR(255) NOT NULL, "Sequence" BIGSERIAL NOT NULL);
					CREATE UNIQUE INDEX "IX_EventInbox_EventId_Consumer_Unique" ON "legacy_inbox"."EventInbox" ("KeyId", "Consumer");
					""");
				await RunScriptTwiceAsync("legacy_inbox");
				Assert.Equal(2, await database.ScalarAsync<int>("""
					SELECT array_length(c.conkey, 1) FROM pg_constraint c
					JOIN pg_class t ON t.oid = c.conrelid JOIN pg_namespace n ON n.oid = t.relnamespace
					WHERE n.nspname = 'legacy_inbox' AND t.relname = 'EventInbox' AND c.contype = 'p'
					"""));
				Assert.Equal(0L, await database.ScalarAsync<long>(
					"SELECT count(*) FROM pg_indexes WHERE schemaname = 'legacy_inbox' AND indexname = 'IX_EventInbox_EventId_Consumer_Unique'"));
				break;

			case SqlDialect.SqlServer:
				await database.ExecuteAsync("""
					IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'legacy_inbox') EXEC('CREATE SCHEMA [legacy_inbox]');
					IF OBJECT_ID('[legacy_inbox].[EventInbox]', 'U') IS NOT NULL DROP TABLE [legacy_inbox].[EventInbox];
					CREATE TABLE [legacy_inbox].[EventInbox] ([KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, [ErrorMessage] NVARCHAR(MAX) NULL,
					    [AttemptCount] INT NOT NULL DEFAULT 0, [NextAttemptOn] DATETIME2 NULL, [ClaimId] UNIQUEIDENTIFIER NULL,
					    [Consumer] NVARCHAR(256) NOT NULL, [Status] NVARCHAR(255) NOT NULL, [CausationId] NVARCHAR(64) NULL,
					    [CorrelationId] NVARCHAR(64) NULL, [CreatedOn] DATETIME2 NOT NULL, [UpdatedOn] DATETIME2 NULL,
					    [DeletedOn] DATETIME2 NULL, [EventName] NVARCHAR(255) NOT NULL, [Sequence] BIGINT IDENTITY(1,1) NOT NULL);
					CREATE UNIQUE INDEX [IX_EventInbox_EventId_Consumer_Unique] ON [legacy_inbox].[EventInbox] ([KeyId], [Consumer]);
					""");
				await RunScriptTwiceAsync("legacy_inbox");
				Assert.Equal(2, await database.ScalarAsync<int>("""
					SELECT COUNT(*) FROM sys.key_constraints kc
					JOIN sys.index_columns ic ON ic.object_id = kc.parent_object_id AND ic.index_id = kc.unique_index_id
					WHERE kc.parent_object_id = OBJECT_ID('[legacy_inbox].[EventInbox]') AND kc.type = 'PK'
					"""));
				Assert.Equal(0, await database.ScalarAsync<int>(
					"SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_EventInbox_EventId_Consumer_Unique' AND object_id = OBJECT_ID('[legacy_inbox].[EventInbox]')"));
				break;

			default:
				// SQLite never had a working event schema to upgrade (Sequence was never generated); the
				// script must still be safe to run at every start.
				await RunScriptTwiceAsync("Event");
				break;
		}
	}

	private async Task RunScriptTwiceAsync(string schema)
	{
		string script = database.Scripts.GetCreateAllTablesScript(schema);
		await database.ExecuteAsync(script);
		await database.ExecuteAsync(script);
	}

	private static LedgerCredited NewEvent() => new() { EventId = Guid.CreateVersion7(), Amount = 10 };

	private async Task<InboxReceiveResult> ReceiveAsync(LedgerCredited @event, string consumer, TimeSpan? lease = null)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IInboxStore>().ReceiveAsync(@event, consumer, lease);
	}

	private Task<long> CountEntriesAsync(Guid eventId) =>
		database.ScalarAsync<long>($"""SELECT count(*) FROM {database.Table("EventInbox")} WHERE {database.KeyEquals("KeyId", eventId)}""");

	private Task<string?> StatusAsync(Guid eventId, string consumer = "billing") =>
		database.ScalarAsync<string>($"""SELECT "Status" FROM {database.Table("EventInbox")} WHERE {database.KeyEquals("KeyId", eventId)} AND "Consumer" = '{consumer}'""");
}

/// <summary>The event types and aggregate used by <see cref="InboxTests{TDatabase}"/>.</summary>
public static class InboxTestModel
{
	public sealed record LedgerCredited : IntegrationEvent
	{
		public int Amount { get; init; }
	}

	public sealed class CountingConsumer(string name) : IEventConsumer<LedgerCredited>, IInboxConsumer
	{
		private int _calls;

		public int Calls => Volatile.Read(ref _calls);

		public string Consumer => name;

		public Task ConsumeAsync(LedgerCredited @event, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref _calls);
			return Task.CompletedTask;
		}
	}
}

[Collection(PostgreSqlCollection.Name)]
public sealed class PostgreSqlInboxTests(PostgreSqlEventStoreFixture database) : InboxTests<PostgreSqlEventStoreFixture>(database);

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerInboxTests(SqlServerEventStoreFixture database) : InboxTests<SqlServerEventStoreFixture>(database);

[Collection(SqliteCollection.Name)]
public sealed class SqliteInboxTests(SqliteEventStoreFixture database) : InboxTests<SqliteEventStoreFixture>(database);
