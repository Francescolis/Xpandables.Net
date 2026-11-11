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

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>Event payloads written under their name and version, and read back through the aliases and upcasters.</summary>
public sealed class EventSerializerTests
{
	private static readonly EventTypeRegistry Types = new(
	[
		new EventTypeInfo(typeof(SerializerRenamed), "Tests.Serializer.Renamed", 3, ["Tests.Serializer.Old"]),
	]);

	private static readonly IJsonSerializerContext Json = new DefaultJsonSerializerContext(
		new JsonSerializerOptions { TypeInfoResolver = SerializerJsonContext.Default });

	[Fact]
	public void Serialize_WritesTheNameAndTheCurrentVersion()
	{
		SerializedEvent written = Serializer().Serialize(new SerializerRenamed { Amount = 5m, Currency = "EUR" });

		Assert.Equal(("Tests.Serializer.Renamed", 3), (written.Name, written.Version));
		Assert.Contains("\"Amount\":5", written.Data, StringComparison.Ordinal);
	}

	[Fact]
	public void CurrentVersion_IsReadAsItIs()
	{
		EventSerializer serializer = Serializer();
		SerializedEvent written = serializer.Serialize(new SerializerRenamed { Amount = 5m, Currency = "EUR" });

		var read = (SerializerRenamed)serializer.Deserialize(written.Name, written.Version, written.Data);

		Assert.Equal((5m, "EUR"), (read.Amount, read.Currency));
	}

	[Fact]
	public void OlderVersion_UnderAnAlias_IsUpcastThroughTheChain()
	{
		EventSerializer serializer = Serializer(new RenameValueToAmount(), new AddCurrency());

		var read = (SerializerRenamed)serializer.Deserialize("Tests.Serializer.Old", 1, """{"Value":7}""");

		Assert.Equal((7m, "USD"), (read.Amount, read.Currency));
	}

	[Fact]
	public void OlderVersion_FromUtf8_IsUpcastThroughTheChain()
	{
		EventSerializer serializer = Serializer(new AddCurrency());

		var read = (SerializerRenamed)serializer.Deserialize("Tests.Serializer.Renamed", 2, """{"Amount":9}"""u8);

		Assert.Equal((9m, "USD"), (read.Amount, read.Currency));
	}

	[Fact]
	public void MissingLink_ThrowsTheUpcastException()
	{
		EventSerializer serializer = Serializer(new AddCurrency());   // nothing reads version 1

		EventUpcastException missing = Assert.Throws<EventUpcastException>(() =>
			serializer.Deserialize("Tests.Serializer.Old", 1, """{"Value":7}"""));

		Assert.Equal(("Tests.Serializer.Renamed", 1, 3), (missing.EventName, missing.FromVersion, missing.ToVersion));
		Assert.Contains("Tests.Serializer.Renamed", missing.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void VersionNewerThanTheType_ThrowsTheUpcastException()
	{
		EventUpcastException newer = Assert.Throws<EventUpcastException>(() =>
			Serializer().Deserialize("Tests.Serializer.Renamed", 4, "{}"));

		Assert.Equal((4, 3), (newer.FromVersion, newer.ToVersion));
	}

	[Fact]
	public void VersionBelowOne_ThrowsTheInvalidVersionMessage()
	{
		EventUpcastException invalid = Assert.Throws<EventUpcastException>(() =>
			Serializer().Deserialize("Tests.Serializer.Renamed", 0, "{}"));

		Assert.Contains("invalid version 0", invalid.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("register", invalid.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void UpcasterKeyedByAnAlias_IsRefused() =>
		Assert.Contains(nameof(AliasUpcaster), Assert.Throws<InvalidOperationException>(() => Serializer(new AliasUpcaster())).Message, StringComparison.Ordinal);

	[Fact]
	public void UpcasterOutsideTheVersionRange_IsRefused()
	{
		Assert.Throws<InvalidOperationException>(() => Serializer(new RangeUpcaster(0)));
		Assert.Throws<InvalidOperationException>(() => Serializer(new RangeUpcaster(3)));
	}

	[Fact]
	public void UnknownName_ThrowsWithTheName() =>
		Assert.Equal("Tests.Serializer.Missing", Assert.Throws<UnknownEventTypeException>(() =>
			Serializer().Deserialize("Tests.Serializer.Missing", 1, "{}")).EventName);

	[Fact]
	public void TwoUpcastersOfOneVersion_AreRefused() =>
		Assert.Throws<InvalidOperationException>(() => Serializer(new AddCurrency(), new AddCurrency()));

	[Fact]
	public void Registrations_BuildTheChain_AndRegisterAnUpcasterTypeOnce()
	{
		var services = new ServiceCollection();
		services.AddSingleton(Types);
		services.AddSingleton(Json);
		services.AddXEventUpcaster<RenameValueToAmount>();
		services.AddXEventUpcaster<AddCurrency>();
		services.AddXEventUpcaster<AddCurrency>();
		services.AddXEventConverters();
		using ServiceProvider provider = services.BuildServiceProvider();

		var read = (SerializerRenamed)provider.GetRequiredService<EventSerializer>()
			.Deserialize("Tests.Serializer.Old", 1, """{"Value":3}""");

		Assert.Equal((3m, "USD"), (read.Amount, read.Currency));
	}

	private static EventSerializer Serializer(params IEventUpcaster[] upcasters) => new(Types, Json, upcasters);

	private sealed class RenameValueToAmount : IEventUpcaster
	{
		public string EventName => "Tests.Serializer.Renamed";

		public int FromVersion => 1;

		public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target)
		{
			JsonObject payload = JsonNode.Parse(ref source)!.AsObject();
			if (payload.Remove("Value", out JsonNode? value))
			{
				payload["Amount"] = value;
			}

			payload.WriteTo(target);
		}
	}

	private sealed class AliasUpcaster : IEventUpcaster
	{
		public string EventName => "Tests.Serializer.Old";

		public int FromVersion => 1;

		public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target) => throw new NotSupportedException();
	}

	private sealed class RangeUpcaster(int fromVersion) : IEventUpcaster
	{
		public string EventName => "Tests.Serializer.Renamed";

		public int FromVersion => fromVersion;

		public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target) => throw new NotSupportedException();
	}

	private sealed class AddCurrency : IEventUpcaster
	{
		public string EventName => "Tests.Serializer.Renamed";

		public int FromVersion => 2;

		public void Upcast(ref Utf8JsonReader source, Utf8JsonWriter target)
		{
			JsonObject payload = JsonNode.Parse(ref source)!.AsObject();
			payload["Currency"] ??= "USD";
			payload.WriteTo(target);
		}
	}
}

[EventName("Tests.Serializer.Renamed", Version = 3)]
[EventNameAlias("Tests.Serializer.Old")]
public sealed record SerializerRenamed : EventBase
{
	public decimal Amount { get; init; }

	public string Currency { get; init; } = "EUR";
}

[JsonSerializable(typeof(SerializerRenamed))]
internal sealed partial class SerializerJsonContext : JsonSerializerContext;
