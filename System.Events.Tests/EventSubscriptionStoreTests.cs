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
using System.Events.Tests.Support;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The subscriptions' state, listed, reset and resumed.</summary>
public sealed class EventSubscriptionStoreTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task List_ReturnsTheSubscriptions_ButNotTheReservedRows()
	{
		Insert("orders", "5:5", "FAULTED", failures: 3, lastError: "boom");
		Insert("$retention", "0:0", "ACTIVE");

		EventSubscriptionInfo info = Assert.Single(await UseAsync(store => store.ListAsync()));

		Assert.Equal(("orders", EventSubscriptionStatus.Faulted, 3, "boom"), (info.Name, info.Status, info.Failures, info.LastError));
		Assert.Equal("5:5", info.Position.ToString());
	}

	[Fact]
	public async Task List_IsOrderedByName()
	{
		Insert("zeta", "1:1", "ACTIVE");
		Insert("alpha", "2:2", "FAULTED");

		Assert.Equal(["alpha", "zeta"], (await UseAsync(store => store.ListAsync())).Select(info => info.Name));
	}

	[Fact]
	public async Task Resume_ClearsTheFault_OnDatabaseTime_AndLeavesTheOtherRows()
	{
		Insert("orders", "5:5", "FAULTED", failures: 3, lastError: "boom");
		Insert("billing", "7:7", "FAULTED", failures: 2, lastError: "other");

		Assert.True(await UseAsync(store => store.ResumeAsync("orders")));

		IReadOnlyList<EventSubscriptionInfo> list = await UseAsync(store => store.ListAsync());
		EventSubscriptionInfo info = Assert.Single(list, info => info.Name == "orders");
		Assert.Equal((EventSubscriptionStatus.Active, 0, (string?)null), (info.Status, info.Failures, info.LastError));
		Assert.Equal("5:5", info.Position.ToString());
		AssertMovedOnDatabaseTime(info);
		AssertUntouched(Assert.Single(list, info => info.Name == "billing"), "7:7", EventSubscriptionStatus.Faulted, 2, "other");
	}

	[Fact]
	public async Task ResetPosition_SetsThePosition_ClearsTheFailures_OnDatabaseTime_AndLeavesTheOtherRows()
	{
		Insert("orders", "5:5", "ACTIVE", failures: 2, lastError: "flaky");
		Insert("billing", "7:7", "ACTIVE", failures: 1, lastError: "other");

		Assert.True(await UseAsync(store => store.ResetPositionAsync("orders", EventPosition.Start)));

		IReadOnlyList<EventSubscriptionInfo> list = await UseAsync(store => store.ListAsync());
		EventSubscriptionInfo info = Assert.Single(list, info => info.Name == "orders");
		Assert.Equal((EventPosition.Start, 0, (string?)null), (info.Position, info.Failures, info.LastError));
		AssertMovedOnDatabaseTime(info);
		AssertUntouched(Assert.Single(list, info => info.Name == "billing"), "7:7", EventSubscriptionStatus.Active, 1, "other");
	}

	[Fact]
	public async Task ResetPosition_OfAFaultedSubscription_KeepsItFaulted()
	{
		Insert("orders", "5:5", "FAULTED", failures: 3, lastError: "boom");

		Assert.True(await UseAsync(store => store.ResetPositionAsync("orders", EventPosition.Start)));

		EventSubscriptionInfo info = Assert.Single(await UseAsync(store => store.ListAsync()));
		Assert.Equal((EventSubscriptionStatus.Faulted, EventPosition.Start), (info.Status, info.Position));
	}

	[Fact] // a batch in flight cannot save over the reset, even when it started from the same position
	public async Task ResetPosition_ReleasesTheLease()
	{
		Insert("orders", "5:5", "ACTIVE", owner: "instance");

		Assert.True(await UseAsync(store => store.ResetPositionAsync("orders", EventPosition.Parse("5:5"))));

		EventSubscriptionInfo info = Assert.Single(await UseAsync(store => store.ListAsync()));
		Assert.Equal(((string?)null, (DateTime?)null), (info.Owner, info.LeaseUntil));
	}

	[Fact]
	public async Task UnknownSubscription_IsReportedAsFalse_AndChangesNoRow()
	{
		Insert("billing", "7:7", "FAULTED", failures: 2, lastError: "other");

		Assert.False(await UseAsync(store => store.ResumeAsync("missing")));
		Assert.False(await UseAsync(store => store.ResetPositionAsync("missing", EventPosition.Start)));

		AssertUntouched(Assert.Single(await UseAsync(store => store.ListAsync())), "7:7", EventSubscriptionStatus.Faulted, 2, "other");
	}

	[Fact] // '$' names are the library's own leases
	public async Task ReservedName_IsRefused()
	{
		Insert("$retention", "0:0", "ACTIVE");

		await Assert.ThrowsAsync<ArgumentException>(() => UseAsync(store => store.ResumeAsync("$retention")));
		await Assert.ThrowsAsync<ArgumentException>(() => UseAsync(store => store.ResetPositionAsync("$retention", EventPosition.Start)));
	}

	[Theory]
	[InlineData("PAUSED", "5:5")]
	[InlineData("ACTIVE", "not-a-position")]
	public async Task MalformedRow_IsReportedWithItsName(string status, string position)
	{
		Insert("orders", "5:5", "ACTIVE");
		Insert("edited", position, status);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => UseAsync(store => store.ListAsync()));
		Assert.Contains("'edited'", exception.Message, StringComparison.Ordinal);
	}

	private static readonly DateTime Inserted = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

	// UpdatedOn moved off the inserted time, to the database's clock, and reads back as UTC.
	private static void AssertMovedOnDatabaseTime(EventSubscriptionInfo info)
	{
		Assert.Equal(DateTimeKind.Utc, info.UpdatedOn.Kind);
		Assert.True(info.UpdatedOn > Inserted, $"UpdatedOn is {info.UpdatedOn:O}.");
	}

	private static void AssertUntouched(EventSubscriptionInfo info, string position, EventSubscriptionStatus status, int failures, string lastError)
	{
		Assert.Equal((position, status, failures, lastError), (info.Position.ToString(), info.Status, info.Failures, info.LastError));
		Assert.Equal(Inserted, info.UpdatedOn);
	}

	private async Task<T> UseAsync<T>(Func<IEventSubscriptionStore, Task<T>> use)
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await use(scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>());
	}

	private void Insert(string name, string position, string status, int failures = 0, string? lastError = null, string? owner = null)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand insert = connection.CreateCommand();
		insert.CommandText = """
			INSERT INTO "EventSubscriptions" ("Name", "Position", "Owner", "LeaseUntil", "Status", "Failures", "LastError", "UpdatedOn")
			VALUES ($name, $position, $owner, CASE WHEN $owner IS NULL THEN NULL ELSE '9999-12-31 00:00:00' END, $status, $failures, $error, '2026-11-10 12:00:00')
			""";
		insert.Parameters.AddWithValue("$owner", (object?)owner ?? DBNull.Value);
		insert.Parameters.AddWithValue("$name", name);
		insert.Parameters.AddWithValue("$position", position);
		insert.Parameters.AddWithValue("$status", status);
		insert.Parameters.AddWithValue("$failures", failures);
		insert.Parameters.AddWithValue("$error", (object?)lastError ?? DBNull.Value);
		insert.ExecuteNonQuery();
	}
}
