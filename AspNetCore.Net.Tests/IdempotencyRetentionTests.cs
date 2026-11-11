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
using System.Handlers;

using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

/// <summary>G4: the expired idempotency entries are deleted by the events' retention purge.</summary>
public sealed class IdempotencyRetentionTests
{
	[Fact]
	public void DataIdempotencyStore_RegistersItsRetentionPurge()
	{
		ServiceDescriptor purge = Assert.Single(
			new ServiceCollection().AddXDataIdempotencyStore().AddXDataIdempotencyStore(),
			static descriptor => descriptor.ServiceType == typeof(IRetentionPurge));

		Assert.Equal("IdempotencyRetentionPurge", purge.ImplementationType?.Name);
		Assert.Equal(ServiceLifetime.Scoped, purge.Lifetime);
	}

	[Theory] // the purge calls the registered store, in the run's scope, unless IdempotencyEntries is off
	[InlineData(true, 7, 1)]
	[InlineData(false, 0, 0)]
	public async Task Purge_CallsTheStoresPurgeExpired_UnlessTurnedOff(bool enabled, int deleted, int calls)
	{
		var store = new CountingStore();
		ServiceCollection services = new();
		services.AddScoped<IIdempotencyStore>(_ => store);   // registered first: AddXDataIdempotencyStore keeps it (TryAdd)
		services.AddXDataIdempotencyStore();
		services.Configure<EventRetentionOptions>(options => options.IdempotencyEntries = enabled);
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		IRetentionPurge purge = Assert.Single(scope.ServiceProvider.GetServices<IRetentionPurge>());

		Assert.Equal(deleted, await purge.PurgeAsync(batchSize: 7));
		Assert.Equal(calls, store.Calls);
	}

	private sealed class CountingStore : IIdempotencyStore
	{
		public int Calls { get; private set; }

		public ValueTask<IdempotencyEntry?> FindAsync(string key, string requestName, string? scope, CancellationToken cancellationToken) =>
			throw new NotSupportedException();

		public ValueTask SaveAsync(IdempotencyEntry entry, CancellationToken cancellationToken) => throw new NotSupportedException();

		public ValueTask<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken)
		{
			Calls++;
			return ValueTask.FromResult(batchSize);
		}
	}
}
