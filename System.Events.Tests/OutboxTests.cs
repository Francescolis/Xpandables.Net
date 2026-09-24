using System.Collections.Concurrent;
using System.Data;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.OutboxTestModel;

namespace System.Events.Tests;

/// <summary>
/// The outbox against a real table.
/// <list type="bullet">
/// <item>An attempt was only counted when the event failed, so an event whose processing brought the
/// process down — and was therefore never failed — was claimed again after every lease expiry, without
/// end.</item>
/// <item>The claim was not returned, and completion and failure ignored it: a worker whose lease had
/// expired overwrote the outcome recorded by the worker that took the event over.</item>
/// <item>There was no way to hand an event back unprocessed: a deferred delivery or a shutdown was
/// recorded as a failure and spent an attempt.</item>
/// </list>
/// </summary>
public abstract class OutboxTests<TDatabase>(TDatabase database) : IAsyncLifetime
	where TDatabase : EventStoreDatabase
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);

	private ServiceProvider _services = null!;

	public async Task InitializeAsync()
	{
		_services = database.CreateServices(typeof(OutboxTestModel));

		// Tests of a collection share the table and run one after another; each one claims from an
		// empty outbox.
		await database.ExecuteAsync($"DELETE FROM {database.Table("EventOutbox")}");
	}

	public async Task DisposeAsync() => await _services.DisposeAsync();

	[Fact]
	public async Task Claiming_Should_Count_An_Attempt_And_Return_The_Claim()
	{
		ShipmentDispatched @event = await EnqueueAsync();

		OutboxClaim claim = await ClaimAsync();

		Assert.NotEqual(Guid.Empty, claim.ClaimId);
		Assert.Equal(@event.EventId, Assert.Single(claim.Events).EventId);
		Assert.Equal("PROCESSING", await StatusAsync(@event.EventId));
		Assert.Equal(1, await AttemptsAsync(@event.EventId));
	}

	[Fact]
	public async Task An_Event_That_Keeps_Crashing_Its_Worker_Should_Stop_At_The_Attempt_Ceiling()
	{
		ShipmentDispatched @event = await EnqueueAsync();
		int deliveries = 0;

		// Each claim is abandoned, as by a worker that crashed: the event is neither completed nor failed.
		for (int round = 0; round < 5; round++)
		{
			OutboxClaim claim = await ClaimAsync(lease: TimeSpan.FromMilliseconds(1), maxAttempts: 3);
			deliveries += claim.Events.Count;
			await Task.Delay(50);
		}

		Assert.Equal(3, deliveries);
		Assert.Equal(3, await AttemptsAsync(@event.EventId));

		// The last claim expired and nothing can take it over: the event is recorded as failed rather
		// than reading as in progress forever.
		await ClaimAsync(maxAttempts: 3);
		Assert.Equal("ONERROR", await StatusAsync(@event.EventId));
	}

	[Fact]
	public async Task A_Worker_Whose_Claim_Was_Taken_Over_Should_Not_Overwrite_The_New_Holder()
	{
		ShipmentDispatched @event = await EnqueueAsync();
		OutboxClaim stale = await ClaimAsync(lease: TimeSpan.FromMilliseconds(1));
		await Task.Delay(50);
		OutboxClaim current = await ClaimAsync();
		Assert.Single(current.Events);

		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();

		await outbox.CompleteAsync([new CompletedOutboxEvent(@event.EventId) { ClaimId = stale.ClaimId }]);
		Assert.Equal("PROCESSING", await StatusAsync(@event.EventId));

		await outbox.FailAsync([new FailedOutboxEvent(@event.EventId, "late failure") { ClaimId = stale.ClaimId }]);
		Assert.Equal("PROCESSING", await StatusAsync(@event.EventId));

		await outbox.CompleteAsync([new CompletedOutboxEvent(@event.EventId) { ClaimId = current.ClaimId }]);
		Assert.Equal("PROCESSED", await StatusAsync(@event.EventId));

		await outbox.FailAsync([new FailedOutboxEvent(@event.EventId, "late failure") { ClaimId = stale.ClaimId }]);
		Assert.Equal("PROCESSED", await StatusAsync(@event.EventId));
	}

	[Fact]
	public async Task Releasing_Should_Give_The_Attempt_Back_And_Honour_The_Delay()
	{
		ShipmentDispatched later = await EnqueueAsync();
		ShipmentDispatched now = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();
		Assert.Equal(2, claim.Events.Count);

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ReleaseAsync(
			[
				new ReleasedOutboxEvent(later.EventId, TimeSpan.FromHours(1)) { ClaimId = claim.ClaimId },
				new ReleasedOutboxEvent(now.EventId, TimeSpan.Zero) { ClaimId = claim.ClaimId }
			]);
		}

		Assert.Equal("PENDING", await StatusAsync(later.EventId));
		Assert.Equal(0, await AttemptsAsync(later.EventId));
		Assert.Equal(0, await AttemptsAsync(now.EventId));

		OutboxClaim again = await ClaimAsync();
		Assert.Equal(now.EventId, Assert.Single(again.Events).EventId);
	}

	[Fact]
	public async Task Failing_Should_Schedule_The_Retry_Without_Counting_A_Second_Attempt()
	{
		ShipmentDispatched @event = await EnqueueAsync();
		OutboxClaim claim = await ClaimAsync();

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			await scope.ServiceProvider.GetRequiredService<IOutboxStore>().FailAsync(
				[new FailedOutboxEvent(@event.EventId, "boom") { ClaimId = claim.ClaimId }]);
		}

		Assert.Equal("ONERROR", await StatusAsync(@event.EventId));
		Assert.Equal(1, await AttemptsAsync(@event.EventId));
		Assert.Empty((await ClaimAsync()).Events);
	}

	[Fact]
	public async Task Concurrent_Claims_Should_Never_Share_An_Event_Nor_Fail()
	{
		// Several rounds: contending claims can deadlock (SQL Server picks a victim), and a claim that fails
		// that way must be attempted again rather than fail the scheduler's run.
		for (int round = 0; round < 5; round++)
		{
			for (int i = 0; i < 20; i++)
			{
				await EnqueueAsync(i % 3 == 0 ? $"order-{round}-{i % 2}" : null);
			}

			var claimed = new ConcurrentBag<Guid>();
			await Parallel.ForAsync(0, 8, async (_, _) =>
			{
				foreach (IIntegrationEvent @event in (await ClaimAsync(maxEvents: 5)).Events)
				{
					claimed.Add(@event.EventId);
				}
			});

			Assert.Equal(claimed.Count, claimed.Distinct().Count());
			await database.ExecuteAsync($"DELETE FROM {database.Table("EventOutbox")}");
		}
	}

	[Fact]
	public async Task A_Later_Event_Of_A_Key_Should_Wait_Until_The_Earlier_One_Is_Delivered()
	{
		ShipmentDispatched first = await EnqueueAsync("order-1");
		OutboxClaim inProgress = await ClaimAsync();
		Assert.Single(inProgress.Events);

		ShipmentDispatched second = await EnqueueAsync("order-1");
		ShipmentDispatched unrelated = await EnqueueAsync();

		// The first event is still being delivered: only the unrelated one may go.
		Assert.Equal(unrelated.EventId, Assert.Single((await ClaimAsync()).Events).EventId);

		await CompleteAsync(first.EventId, inProgress.ClaimId);
		Assert.Equal(second.EventId, Assert.Single((await ClaimAsync()).Events).EventId);
	}

	[Fact]
	public async Task A_Failed_Event_Should_Hold_Its_Key_Back_Until_Its_Retry()
	{
		ShipmentDispatched first = await EnqueueAsync("order-2");
		ShipmentDispatched second = await EnqueueAsync("order-2");
		OutboxClaim claim = await ClaimAsync();
		Assert.Equal([first.EventId, second.EventId], claim.Events.Select(e => e.EventId));

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			await outbox.FailAsync([new FailedOutboxEvent(first.EventId, "boom") { ClaimId = claim.ClaimId }]);
			await outbox.ReleaseAsync([new ReleasedOutboxEvent(second.EventId, TimeSpan.Zero) { ClaimId = claim.ClaimId }]);
		}

		Assert.Empty((await ClaimAsync()).Events);

		await database.ExecuteAsync($"""UPDATE {database.Table("EventOutbox")} SET "NextAttemptOn" = {database.OneMinuteAgo} WHERE {database.KeyEquals("KeyId", first.EventId)}""");
		Assert.Equal([first.EventId, second.EventId], (await ClaimAsync()).Events.Select(e => e.EventId));
	}

	[Fact]
	public async Task An_Event_That_Exhausted_Its_Attempts_Should_No_Longer_Hold_Its_Key_Back()
	{
		ShipmentDispatched first = await EnqueueAsync("order-3");
		ShipmentDispatched second = await EnqueueAsync("order-3");
		OutboxClaim claim = await ClaimAsync(maxAttempts: 1);

		await using (AsyncServiceScope scope = _services.CreateAsyncScope())
		{
			IOutboxStore outbox = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
			await outbox.FailAsync([new FailedOutboxEvent(first.EventId, "poison") { ClaimId = claim.ClaimId }]);
			await outbox.ReleaseAsync([new ReleasedOutboxEvent(second.EventId, TimeSpan.Zero) { ClaimId = claim.ClaimId }]);
		}

		Assert.Equal(second.EventId, Assert.Single((await ClaimAsync(maxAttempts: 1)).Events).EventId);
		Assert.Equal("ONERROR", await StatusAsync(first.EventId));
	}

	[Fact]
	public async Task An_Ordering_Key_Longer_Than_The_Column_Should_Be_Rejected()
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		var @event = new ShipmentDispatched { EventId = Guid.CreateVersion7(), Key = new string('k', 257) };

		await Assert.ThrowsAsync<ArgumentException>(() =>
			scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([@event]));
	}

	[Fact]
	public async Task Schema_Script_Should_Add_The_Ordering_Key_To_A_10_0_Outbox_And_Stay_Idempotent()
	{
		switch (database.Dialect)
		{
			case SqlDialect.PostgreSql:
				await database.ExecuteAsync("""
					DROP SCHEMA IF EXISTS "legacy_outbox" CASCADE;
					CREATE SCHEMA "legacy_outbox";
					CREATE TABLE "legacy_outbox"."EventOutbox" ("KeyId" UUID NOT NULL PRIMARY KEY, "ErrorMessage" TEXT NULL,
					    "AttemptCount" INTEGER NOT NULL DEFAULT 0, "NextAttemptOn" TIMESTAMP NULL, "ClaimId" UUID NULL,
					    "Status" VARCHAR(255) NOT NULL, "CausationId" VARCHAR(64) NULL, "CorrelationId" VARCHAR(64) NULL,
					    "CreatedOn" TIMESTAMP NOT NULL, "UpdatedOn" TIMESTAMP NULL, "DeletedOn" TIMESTAMP NULL,
					    "EventName" VARCHAR(255) NOT NULL, "EventData" TEXT NOT NULL, "Sequence" BIGSERIAL NOT NULL);
					""");
				await RunScriptTwiceAsync("legacy_outbox");
				Assert.Equal(1L, await database.ScalarAsync<long>(
					"SELECT count(*) FROM information_schema.columns WHERE table_schema = 'legacy_outbox' AND table_name = 'EventOutbox' AND column_name = 'OrderingKey'"));
				Assert.Equal(1L, await database.ScalarAsync<long>(
					"SELECT count(*) FROM pg_indexes WHERE schemaname = 'legacy_outbox' AND indexname = 'IX_EventOutbox_OrderingKey_Sequence'"));
				break;

			case SqlDialect.SqlServer:
				await database.ExecuteAsync("""
					IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'legacy_outbox') EXEC('CREATE SCHEMA [legacy_outbox]');
					IF OBJECT_ID('[legacy_outbox].[EventOutbox]', 'U') IS NOT NULL DROP TABLE [legacy_outbox].[EventOutbox];
					CREATE TABLE [legacy_outbox].[EventOutbox] ([KeyId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, [ErrorMessage] NVARCHAR(MAX) NULL,
					    [AttemptCount] INT NOT NULL DEFAULT 0, [NextAttemptOn] DATETIME2 NULL, [ClaimId] UNIQUEIDENTIFIER NULL,
					    [Status] NVARCHAR(255) NOT NULL, [CausationId] NVARCHAR(64) NULL, [CorrelationId] NVARCHAR(64) NULL,
					    [CreatedOn] DATETIME2 NOT NULL, [UpdatedOn] DATETIME2 NULL, [DeletedOn] DATETIME2 NULL,
					    [EventName] NVARCHAR(255) NOT NULL, [EventData] NVARCHAR(MAX) NOT NULL, [Sequence] BIGINT IDENTITY(1,1) NOT NULL);
					""");
				await RunScriptTwiceAsync("legacy_outbox");
				Assert.NotNull(await database.ScalarAsync<int?>("SELECT COL_LENGTH('[legacy_outbox].[EventOutbox]', 'OrderingKey')"));
				Assert.Equal(1, await database.ScalarAsync<int>(
					"SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_EventOutbox_OrderingKey_Sequence' AND object_id = OBJECT_ID('[legacy_outbox].[EventOutbox]')"));
				break;

			default:
				// SQLite had no working event schema before 10.1: the column is part of the table itself.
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

	private async Task CompleteAsync(Guid eventId, Guid claimId)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
			.CompleteAsync([new CompletedOutboxEvent(eventId) { ClaimId = claimId }]);
	}

	private async Task<ShipmentDispatched> EnqueueAsync(string? key = null)
	{
		var @event = new ShipmentDispatched { EventId = Guid.CreateVersion7(), Parcel = "P-1", Key = key };
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IOutboxStore>().EnqueueAsync([@event]);
		return @event;
	}

	private async Task<OutboxClaim> ClaimAsync(int maxEvents = 10, TimeSpan? lease = null, int maxAttempts = 5)
	{
		await using AsyncServiceScope scope = _services.CreateAsyncScope();
		return await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(maxEvents, lease ?? Lease, maxAttempts);
	}

	private Task<string?> StatusAsync(Guid eventId) =>
		database.ScalarAsync<string>($"""SELECT "Status" FROM {database.Table("EventOutbox")} WHERE {database.KeyEquals("KeyId", eventId)}""");

	private Task<int> AttemptsAsync(Guid eventId) =>
		database.ScalarAsync<int>($"""SELECT "AttemptCount" FROM {database.Table("EventOutbox")} WHERE {database.KeyEquals("KeyId", eventId)}""");
}

/// <summary>The event types used by <see cref="OutboxTests{TDatabase}"/>.</summary>
public static class OutboxTestModel
{
	public sealed record ShipmentDispatched : IntegrationEvent
	{
		public string Parcel { get; init; } = string.Empty;

		public string? Key { get; init; }

		public override string? OrderingKey => Key;
	}
}

[Collection(PostgreSqlCollection.Name)]
public sealed class PostgreSqlOutboxTests(PostgreSqlEventStoreFixture database) : OutboxTests<PostgreSqlEventStoreFixture>(database);

[Collection(SqlServerCollection.Name)]
public sealed class SqlServerOutboxTests(SqlServerEventStoreFixture database) : OutboxTests<SqlServerEventStoreFixture>(database);

[Collection(SqliteCollection.Name)]
public sealed class SqliteOutboxTests(SqliteEventStoreFixture database) : OutboxTests<SqliteEventStoreFixture>(database);
