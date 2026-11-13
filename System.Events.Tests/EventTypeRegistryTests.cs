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

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>The registry of persisted event names, aliases and versions, by hand and as the generator registers it.</summary>
public sealed class EventTypeRegistryTests
{
	private static readonly EventTypeRegistry Registry = new(
	[
		new EventTypeInfo(typeof(RegistryRenamed), "Tests.Registry.Renamed", 3, ["Tests.Registry.Old", "Tests.Registry.Older"]),
		new EventTypeInfo(typeof(RegistryPlain), nameof(RegistryPlain), 1, []),
	]);

	[Fact]
	public void GetInfo_GivesTheNameAndTheVersionToWriteWith()
	{
		EventTypeInfo info = Registry.GetInfo(typeof(RegistryRenamed));

		Assert.Equal(("Tests.Registry.Renamed", 3), (info.Name, info.Version));
	}

	[Theory]
	[InlineData("Tests.Registry.Renamed")]
	[InlineData("Tests.Registry.Old")]
	[InlineData("Tests.Registry.Older")]
	public void Resolve_ByTheNameOrAnAlias_GivesTheType(string name) =>
		Assert.Equal(typeof(RegistryRenamed), Registry.Resolve(name).Type);

	[Fact]
	public void Resolve_AnUnknownName_ThrowsWithTheName()
	{
		UnknownEventTypeException unknown = Assert.Throws<UnknownEventTypeException>(() => Registry.Resolve("Tests.Registry.Missing"));

		Assert.Equal("Tests.Registry.Missing", unknown.EventName);
		Assert.Contains("Tests.Registry.Missing", unknown.Message, StringComparison.Ordinal);
		Assert.False(Registry.TryResolve("Tests.Registry.Missing", out _));
	}

	[Fact]
	public void GetInfo_AnUnregisteredType_Throws() =>
		Assert.Throws<InvalidOperationException>(() => Registry.GetInfo(typeof(string)));

	[Fact]
	public void TwoTypesClaimingOneName_AreRefused() =>
		Assert.Throws<ArgumentException>(() => new EventTypeRegistry(
		[
			new EventTypeInfo(typeof(RegistryRenamed), "Tests.Registry.Renamed", 1, ["shared"]),
			new EventTypeInfo(typeof(RegistryPlain), "Tests.Registry.Plain", 1, ["shared"]),
		]));

	[Fact]
	public void AVersionBelowOne_IsRefused() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new EventTypeInfo(typeof(RegistryPlain), "Tests.Registry.Plain", 0, []));

	[Fact]
	public void ATypeGivenTwice_IsRefused() =>
		Assert.Throws<ArgumentException>(() => new EventTypeRegistry(
		[
			new EventTypeInfo(typeof(RegistryPlain), "Tests.Registry.Plain", 1, []),
			new EventTypeInfo(typeof(RegistryPlain), "Tests.Registry.Plain.Again", 1, []),
		]));

	[Fact]
	public void TwoTypesSharingAName_AreRefused() =>
		Assert.Throws<ArgumentException>(() => new EventTypeRegistry(
		[
			new EventTypeInfo(typeof(RegistryRenamed), "Tests.Registry.Shared", 1, []),
			new EventTypeInfo(typeof(RegistryPlain), "Tests.Registry.Shared", 1, []),
		]));

	[Fact]
	public void AnEventNameVersionBelowOne_IsRefused() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new EventNameAttribute("Tests.Registry.Plain") { Version = 0 });

	[Theory]
	[InlineData("")]
	[InlineData(" ")]
	public void AnEmptyAlias_IsRefused(string alias) =>
		Assert.Throws<ArgumentException>(() => new EventNameAliasAttribute(alias));

	[Fact]
	public void GeneratedRegistration_RegistersTheAssemblyEvents_WithTheirVersionsAndAliases()
	{
		var services = new ServiceCollection();
		services.AddXSystemEventsTestsCacheTypes();
		using ServiceProvider provider = services.BuildServiceProvider();

		EventTypeRegistry registry = provider.GetRequiredService<EventTypeRegistry>();

		EventTypeInfo renamed = registry.GetInfo(typeof(RegistryRenamed));
		Assert.Equal(("Tests.Registry.Renamed", 3), (renamed.Name, renamed.Version));
		Assert.Equal(new[] { "Tests.Registry.Old", "Tests.Registry.Older" }, renamed.Aliases);
		Assert.Equal(typeof(RegistryRenamed), registry.Resolve("Tests.Registry.Old").Type);
		EventTypeInfo plain = registry.GetInfo(typeof(RegistryPlain));
		Assert.Equal((nameof(RegistryPlain), 1), (plain.Name, plain.Version));
	}

	[Fact] // each project calls its own AddX{Assembly}CacheTypes(): the registry merges every project's events
	public void AddXEventTypes_MergesTheContributionsOfEveryAssembly()
	{
		var services = new ServiceCollection();
		services.AddXSystemEventsTestsCacheTypes();
		services.AddXEventTypes(new EventTypeRegistration("Shipping", [new EventTypeInfo(typeof(ShippedElsewhere), "Tests.Registry.Shipped", 1, [])]));
		services.AddXEventTypes(new EventTypeRegistration("Shipping", [new EventTypeInfo(typeof(string), "Ignored", 1, [])]));
		using ServiceProvider provider = services.BuildServiceProvider();

		EventTypeRegistry registry = provider.GetRequiredService<EventTypeRegistry>();

		Assert.Equal(typeof(ShippedElsewhere), registry.Resolve("Tests.Registry.Shipped").Type);
		Assert.Equal(typeof(RegistryRenamed), registry.Resolve("Tests.Registry.Old").Type);
		Assert.False(registry.TryResolve("Ignored", out _));
	}

	private sealed record ShippedElsewhere;
}

[EventName("Tests.Registry.Renamed", Version = 3)]
[EventNameAlias("Tests.Registry.Old")]
[EventNameAlias("Tests.Registry.Older")]
public sealed record RegistryRenamed : EventBase;

public sealed record RegistryPlain : EventBase;
