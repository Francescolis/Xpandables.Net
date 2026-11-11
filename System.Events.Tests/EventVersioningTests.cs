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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Rows carry their event version, and a row stored by an older application is read through the alias and the
/// upcasters.</summary>
public sealed class EventVersioningTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	[Fact]
	public async Task StoredRow_CarriesTheNameAndTheVersionOfTheType()
	{
		await using ServiceProvider provider = _database.CreateProvider(json: VersioningJsonContext.Default);

		await AppendAsync(provider, Guid.CreateVersion7());

		using SqliteConnection connection = _database.OpenEventDatabase();
		using SqliteCommand select = connection.CreateCommand();
		select.CommandText = "SELECT \"EventName\", \"EventVersion\" FROM \"EventDomain\"";
		using SqliteDataReader reader = select.ExecuteReader();
		Assert.True(reader.Read());
		Assert.Equal(("Tests.Versioning.Priced", 2L), (reader.GetString(0), reader.GetInt64(1)));
	}

	[Fact]
	public async Task StoredRow_AtTheTypesVersion_IsReadWithoutUpcasting()
	{
		// The row's version 2 is read back: were it read as the default 1, the upcaster would set USD.
		await using ServiceProvider provider = _database.CreateProvider(
			json: VersioningJsonContext.Default,
			configure: services => services.AddXEventUpcaster<PricedFromVersionOne>());
		Guid id = Guid.CreateVersion7();

		await AppendAsync(provider, id);

		var priced = (VersioningPriced)Assert.Single(await SqliteEventsDatabase.ReadStreamAsync(provider, id)).Event;
		Assert.Equal("EUR", priced.Currency);
	}

	[Fact]
	public async Task StoredRow_AtAnOlderVersion_IsUpcastWhenRead()
	{
		Guid id = Guid.CreateVersion7();

		// Written by an application whose event was "Tests.Versioning.Old", at version 1.
		await using (ServiceProvider older = _database.CreateProvider(json: VersioningJsonContext.Default, configure: services =>
			services.AddSingleton(new EventTypeRegistry([new EventTypeInfo(typeof(VersioningPriced), "Tests.Versioning.Old", 1, [])]))))
		{
			await AppendAsync(older, id);
		}

		await using ServiceProvider current = _database.CreateProvider(
			json: VersioningJsonContext.Default,
			configure: services => services.AddXEventUpcaster<PricedFromVersionOne>());

		var priced = (VersioningPriced)Assert.Single(await SqliteEventsDatabase.ReadStreamAsync(current, id)).Event;

		Assert.Equal((4m, "USD"), (priced.Amount, priced.Currency));
	}

	[Fact]
	public async Task StoredRow_UnderAnUnknownName_ThrowsWithTheName()
	{
		Guid id = Guid.CreateVersion7();
		await using (ServiceProvider older = _database.CreateProvider(json: VersioningJsonContext.Default, configure: services =>
			services.AddSingleton(new EventTypeRegistry([new EventTypeInfo(typeof(VersioningPriced), "Tests.Versioning.Gone", 1, [])]))))
		{
			await AppendAsync(older, id);
		}

		await using ServiceProvider current = _database.CreateProvider(json: VersioningJsonContext.Default);

		UnknownEventTypeException unknown = await Assert.ThrowsAsync<UnknownEventTypeException>(() => SqliteEventsDatabase.ReadStreamAsync(current, id));
		Assert.Equal("Tests.Versioning.Gone", unknown.EventName);
	}

	private static async Task AppendAsync(ServiceProvider provider, Guid id)
	{
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<IEventStore>().AppendToStreamAsync(new AppendRequest
		{
			StreamId = id,
			Events = [new VersioningPriced { StreamId = id, Amount = 4m }],
			ExpectedVersion = -1,
		});
	}
}

[EventName("Tests.Versioning.Priced", Version = 2)]
[EventNameAlias("Tests.Versioning.Old")]
public sealed record VersioningPriced : DomainEvent
{
	public decimal Amount { get; init; }

	public string Currency { get; init; } = "EUR";
}

/// <summary>Version 1 had no currency: it was always USD.</summary>
public sealed class PricedFromVersionOne : IEventUpcaster
{
	public string EventName => "Tests.Versioning.Priced";

	public int FromVersion => 1;

	public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target)
	{
		JsonObject payload = JsonNode.Parse(ref source)!.AsObject();
		payload["Currency"] = "USD";
		payload.WriteTo(target);
	}
}

[JsonSerializable(typeof(VersioningPriced))]
internal sealed partial class VersioningJsonContext : JsonSerializerContext;
