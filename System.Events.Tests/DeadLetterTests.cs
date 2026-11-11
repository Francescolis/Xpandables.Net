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

/// <summary>G3: parked outbox events and suspended inbox receipts are listed, requeued and purged.</summary>
public sealed class DeadLetterTests : IDisposable
{
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
	private readonly SqliteEventsDatabase _database = new();
	private readonly ServiceProvider _provider;

	public DeadLetterTests() => _provider = _database.CreateProvider(configure: services => services
		.Configure<SchedulerOptions>(options => options.MaxSchedulerRetries = 1)
		.Configure<InboxOptions>(options => options.MaxAttempts = 1));

	public void Dispose()
	{
		_provider.Dispose();
		_database.Dispose();
	}

	[Fact]
	public async Task ListParked_ReturnsTheParkedEvents_WithTheirError()
	{
		SqliteShipped parked = await EnqueueAsync();
		await EnqueueAsync();
		await ParkAsync(parked);

		ParkedOutboxEvent listed = Assert.Single(await Outbox(outbox => outbox.ListParkedAsync(0, 10)));

		Assert.Equal(parked.EventId, listed.EventId);
		Assert.Equal("poison", listed.ErrorMessage);
		Assert.Equal(1, listed.AttemptCount);
	}

	[Fact]
	public async Task Requeue_ResetsTheEvent_AndItIsClaimedAgain()
	{
		SqliteShipped parked = await EnqueueAsync();
		await ParkAsync(parked);

		Assert.True(await Outbox(outbox => outbox.RequeueAsync(parked.EventId)));
		Assert.False(await Outbox(outbox => outbox.RequeueAsync(parked.EventId)));   // no longer parked
		OutboxClaim claim = await Outbox(outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1));

		Assert.Equal(1, claim.AttemptCounts[parked.EventId]);
	}

	[Fact] // a parked event claimed again is under a live lease: not parked any more, so neither requeued nor purged
	public async Task AnEventHeldUnderALiveLease_IsNeitherRequeuedNorPurged()
	{
		SqliteShipped parked = await EnqueueAsync();
		await ParkAsync(parked);
		Assert.True(await Outbox(outbox => outbox.RequeueAsync(parked.EventId)));
		await Outbox(outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1));   // attempt 1 of 1, leased

		Assert.False(await Outbox(outbox => outbox.RequeueAsync(parked.EventId)));
		Assert.Equal(0, await Outbox(outbox => outbox.PurgeParkedAsync(DateTimeOffset.UtcNow.AddMinutes(1))));
		Assert.Empty(await Outbox(outbox => outbox.ListParkedAsync(0, 10)));
	}

	[Fact]
	public async Task RequeueAllParked_ReturnsHowManyWereRequeued()
	{
		SqliteShipped first = await EnqueueAsync();
		SqliteShipped second = await EnqueueAsync();
		await ParkAsync(first, second);

		Assert.Equal(2, await Outbox(outbox => outbox.RequeueAllParkedAsync()));
		Assert.Empty(await Outbox(outbox => outbox.ListParkedAsync(0, 10)));
	}

	[Fact]
	public async Task PurgeParked_DeletesTheParkedEventsOlderThanTheCutoff()
	{
		SqliteShipped parked = await EnqueueAsync();
		await ParkAsync(parked);

		Assert.Equal(0, await Outbox(outbox => outbox.PurgeParkedAsync(DateTimeOffset.UtcNow.AddHours(-1))));
		Assert.Equal(1, await Outbox(outbox => outbox.PurgeParkedAsync(DateTimeOffset.UtcNow.AddMinutes(1))));
		Assert.Empty(await Outbox(outbox => outbox.ListParkedAsync(0, 10)));
	}

	[Fact]
	public async Task SuspendedInboxEvents_AreListedRequeuedAndPurged_PerConsumer()
	{
		var shipped = new SqliteShipped { Reference = "suspended" };
		await SuspendAsync(shipped, "billing");
		await SuspendAsync(shipped, "audit");

		Assert.Equal(2, (await Inbox(inbox => inbox.ListSuspendedAsync(null, 0, 10))).Count);
		SuspendedInboxEvent billing = Assert.Single(await Inbox(inbox => inbox.ListSuspendedAsync("billing", 0, 10)));
		Assert.Equal("poison", billing.ErrorMessage);

		Assert.True(await Inbox(inbox => inbox.RequeueAsync(shipped.EventId, "billing")));
		Assert.Equal(EventStatus.ACCEPTED, (await Inbox(inbox => inbox.ReceiveAsync(shipped, "billing"))).Status);
		Assert.Equal(1, await Inbox(inbox => inbox.PurgeSuspendedAsync(DateTimeOffset.UtcNow.AddMinutes(1), "audit")));
		Assert.Empty(await Inbox(inbox => inbox.ListSuspendedAsync(null, 0, 10)));
	}

	private async Task<SqliteShipped> EnqueueAsync()
	{
		var shipped = new SqliteShipped { Reference = Guid.NewGuid().ToString("N") };
		await Outbox(async outbox =>
		{
			await outbox.EnqueueAsync([shipped]);
			return true;
		});
		return shipped;
	}

	// Claims everything, fails the given events (one attempt: parked), completes the others.
	private async Task ParkAsync(params SqliteShipped[] parked)
	{
		OutboxClaim claim = await Outbox(outbox => outbox.ClaimAsync(10, Lease, maxAttempts: 1));
		HashSet<Guid> failing = [.. parked.Select(shipped => shipped.EventId)];
		await Outbox(async outbox =>
		{
			await outbox.FailAsync([.. failing.Select(id => new FailedOutboxEvent(id, "poison") { ClaimId = claim.ClaimId })]);
			CompletedOutboxEvent[] others = [.. claim.Events
				.Where(e => !failing.Contains(e.EventId))
				.Select(e => new CompletedOutboxEvent(e.EventId) { ClaimId = claim.ClaimId })];
			if (others.Length > 0)
			{
				await outbox.CompleteAsync(others);
			}

			return true;
		});
	}

	// One attempt that fails: the consumer's receipt is suspended.
	private async Task SuspendAsync(SqliteShipped shipped, string consumer)
	{
		InboxReceiveResult received = await Inbox(inbox => inbox.ReceiveAsync(shipped, consumer));
		await Inbox(async inbox =>
		{
			await inbox.FailAsync(CancellationToken.None, new FailedInboxEvent(shipped.EventId, consumer, "poison") { ClaimId = received.ClaimId });
			return true;
		});
	}

	private async Task<T> Outbox<T>(Func<IOutboxStore, Task<T>> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IOutboxStore>());
	}

	private async Task<T> Inbox<T>(Func<IInboxStore, Task<T>> action)
	{
		await using AsyncServiceScope scope = _provider.CreateAsyncScope();
		return await action(scope.ServiceProvider.GetRequiredService<IInboxStore>());
	}
}
