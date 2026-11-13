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

/// <summary>
/// The persisted event-name discriminator, as the generated registry gives it.
/// </summary>
/// <remarks>The simple CLR type name couples persisted rows to the class name — renaming the class orphans every row
/// already written — and is not unique: two events with the same class name in different namespaces collide. A declared
/// name is a wire contract, read at compile time.</remarks>
public sealed class EventNameTests
{
	private static readonly EventTypeRegistry Generated = CreateGenerated();

	[Fact]
	public void UndecoratedEvent_IsWrittenUnderItsSimpleTypeName() =>
		Assert.Equal(nameof(PlainEvent), Generated.GetInfo(typeof(PlainEvent)).Name);

	[Fact]
	public void DecoratedEvent_IsWrittenUnderTheDeclaredName() =>
		Assert.Equal("Ordering.OrderPlaced.v1", Generated.GetInfo(typeof(DecoratedEvent)).Name);

	[Fact]
	public void EventName_IsNotInheritedFromABaseType() =>
		// An inherited name would make a derived event masquerade as its base in the store.
		Assert.Equal(nameof(DerivedFromDecorated), Generated.GetInfo(typeof(DerivedFromDecorated)).Name);

	[Fact]
	public void EmptyName_IsRejected() =>
		Assert.Throws<ArgumentException>(() => new EventNameAttribute("  "));

	[Fact]
	public void VersionBelowOne_IsRejected() =>
		Assert.Throws<ArgumentOutOfRangeException>(() => new EventNameAttribute("Ordering.Voided") { Version = 0 });

	[Fact]
	public void EmptyAlias_IsRejected() =>
		Assert.Throws<ArgumentException>(() => new EventNameAliasAttribute(" "));

	[Fact]
	public void FormerName_ResolvesToTheRenamedType_WhichIsWrittenUnderItsNewName()
	{
		// RegistryRenamed (EventTypeRegistryTests.cs, Task F.3) keeps "Tests.Registry.Old" as an [EventNameAlias].
		EventTypeInfo renamed = Generated.Resolve("Tests.Registry.Old");

		Assert.Equal((typeof(RegistryRenamed), "Tests.Registry.Renamed"), (renamed.Type, renamed.Name));
	}

	private static EventTypeRegistry CreateGenerated()
	{
		var services = new ServiceCollection();
		services.AddXSystemEventsTestsCacheTypes();
		return services.BuildServiceProvider().GetRequiredService<EventTypeRegistry>();
	}
}

public sealed record PlainEvent : EventBase;

[EventName("Ordering.OrderPlaced.v1")]
public record DecoratedEvent : EventBase;

public sealed record DerivedFromDecorated : DecoratedEvent;
