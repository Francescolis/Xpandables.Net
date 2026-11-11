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
using System.Events.IntegrationTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.IntegrationTests;

/// <summary>A soft delete and an append race for the stream's next version: the unique index lets one of them win.</summary>
public abstract class DeleteTests(EventsFixture fixture)
{
	protected EventsFixture Fixture { get; } = fixture;

	[Fact]
	public async Task SoftDelete_RacedByAnAppend_ThrowsAndDeletesNothing()
	{
		var hook = new CommandHook();
		await using ServiceProvider deleting = Fixture.CreateProvider(
			configure: services => services.AddSingleton(hook),
			configureData: data => data.AddInterceptor<HookInterceptor>());
		await using ServiceProvider appending = Fixture.CreateProvider();
		Guid id = Guid.CreateVersion7();
		await EventsFixture.AppendAsync(appending, id, expectedVersion: -1, count: 2);

		// Just before the tombstone takes version 2, another connection appends version 2.
		hook.Once(context => CommandHook.IsInsertInto(context, "EventDomain"), () => EventsFixture.AppendAsync(appending, id, expectedVersion: 1, count: 1));

		await using (AsyncServiceScope scope = deleting.CreateAsyncScope())
		{
			EventStreamConcurrencyException conflict = await Assert.ThrowsAsync<EventStreamConcurrencyException>(() =>
				scope.ServiceProvider.GetRequiredService<IEventStore>()
					.DeleteStreamAsync(new DeleteStreamRequest { StreamId = id, HardDelete = false, ExpectedVersion = 1 }));
			Assert.Equal(2L, conflict.ActualVersion);
		}

		await using AsyncServiceScope reader = appending.CreateAsyncScope();
		IEventStore store = reader.ServiceProvider.GetRequiredService<IEventStore>();
		Assert.True(await store.StreamExistsAsync(id));
		Assert.Equal(2, await store.GetStreamVersionAsync(id));
	}
}

public sealed class SqlServerDeleteTests(SqlServerEventsFixture fixture) : DeleteTests(fixture), IClassFixture<SqlServerEventsFixture>;

public sealed class PostgreSqlDeleteTests(PostgreSqlEventsFixture fixture) : DeleteTests(fixture), IClassFixture<PostgreSqlEventsFixture>;
