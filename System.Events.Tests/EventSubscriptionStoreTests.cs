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
	public async Task Resume_ClearsTheFault()
	{
		Insert("orders", "5:5", "FAULTED", failures: 3, lastError: "boom");

		Assert.True(await UseAsync(store => store.ResumeAsync("orders")));

		EventSubscriptionInfo info = Assert.Single(await UseAsync(store => store.ListAsync()));
		Assert.Equal((EventSubscriptionStatus.Active, 0, (string?)null), (info.Status, info.Failures, info.LastError));
		Assert.Equal("5:5", info.Position.ToString());
	}

	[Fact]
	public async Task ResetPosition_SetsThePosition_AndClearsTheFailures()
	{
		Insert("orders", "5:5", "ACTIVE", failures: 2, lastError: "flaky");

		Assert.True(await UseAsync(store => store.ResetPositionAsync("orders", EventPosition.Start)));

		EventSubscriptionInfo info = Assert.Single(await UseAsync(store => store.ListAsync()));
		Assert.Equal((EventPosition.Start, 0, (string?)null), (info.Position, info.Failures, info.LastError));
	}

	[Fact]
	public async Task UnknownSubscription_IsReportedAsFalse()
	{
		Assert.False(await UseAsync(store => store.ResumeAsync("missing")));
		Assert.False(await UseAsync(store => store.ResetPositionAsync("missing", EventPosition.Start)));
	}

	private async Task<T> UseAsync<T>(Func<IEventSubscriptionStore, Task<T>> use)
	{
		await using ServiceProvider provider = _database.CreateProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		return await use(scope.ServiceProvider.GetRequiredService<IEventSubscriptionStore>());
	}

	private void Insert(string name, string position, string status, int failures = 0, string? lastError = null)
	{
		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand insert = connection.CreateCommand();
		insert.CommandText = """
			INSERT INTO "EventSubscriptions" ("Name", "Position", "Owner", "LeaseUntil", "Status", "Failures", "LastError", "UpdatedOn")
			VALUES ($name, $position, NULL, NULL, $status, $failures, $error, '2026-11-10 12:00:00')
			""";
		insert.Parameters.AddWithValue("$name", name);
		insert.Parameters.AddWithValue("$position", position);
		insert.Parameters.AddWithValue("$status", status);
		insert.Parameters.AddWithValue("$failures", failures);
		insert.Parameters.AddWithValue("$error", (object?)lastError ?? DBNull.Value);
		insert.ExecuteNonQuery();
	}
}
