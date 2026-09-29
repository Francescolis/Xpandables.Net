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

namespace System.Events.Tests;

/// <summary>
/// Covers the persisted event-name discriminator.
/// </summary>
/// <remarks>
/// <para><c>GetEventName()</c> returned <c>GetType().Name</c>, so the store's discriminator was the simple CLR type
/// name. That couples persisted rows to the class name — renaming the class orphans every row already written —
/// and it is not unique: two events with the same class name in different namespaces are indistinguishable once
/// stored.</para>
/// <para>The type registry made the second problem silent. It registered names with <c>TryAdd</c>, so on a
/// collision it kept whichever type was enumerated first and discarded the other with no diagnostic; rows written
/// for the losing type then resolved to the wrong CLR type or failed to resolve at all, arbitrarily far from the
/// cause.</para>
/// </remarks>
public sealed class EventNameTests
{
    [Fact]
    public void UndecoratedEvent_StillUsesTheSimpleTypeName() =>
        // The fallback is kept so stores already written without the attribute keep resolving.
        Assert.Equal(nameof(PlainEvent), ((IEvent)new PlainEvent()).GetEventName());

    [Fact]
    public void DecoratedEvent_UsesTheDeclaredName() =>
        Assert.Equal("Ordering.OrderPlaced.v1", ((IEvent)new DecoratedEvent()).GetEventName());

    [Fact]
    public void DeclaredName_SurvivesARenameOfTheClass() =>
        // The point of the attribute: the wire contract is stated separately from the type, so the class can
        // be renamed or moved without orphaning stored rows.
        Assert.Equal("Ordering.OrderPlaced.v1", EventNameResolver.GetName(typeof(DecoratedEvent)));

    [Fact]
    public void HasDeclaredName_DistinguishesTheTwo()
    {
        Assert.True(EventNameResolver.HasDeclaredName(typeof(DecoratedEvent)));
        Assert.False(EventNameResolver.HasDeclaredName(typeof(PlainEvent)));
    }

    [Fact]
    public void EventName_IsNotInheritedFromABaseType() =>
        // An inherited name would make a derived event masquerade as its base in the store.
        Assert.Equal(nameof(DerivedFromDecorated), ((IEvent)new DerivedFromDecorated()).GetEventName());

    [Fact]
    public void EmptyName_IsRejected() =>
        Assert.Throws<ArgumentException>(() => new EventNameAttribute("  "));

    [Fact]
    public void NullType_IsRejected() =>
        Assert.Throws<ArgumentNullException>(() => EventNameResolver.GetName(null!));

    [Fact]
    public void Resolver_ResolvesARegisteredName() =>
        Assert.Equal(typeof(PlainEvent), new CacheTypeResolver(new Dictionary<string, Type> { [nameof(PlainEvent)] = typeof(PlainEvent) }).Resolve(nameof(PlainEvent)));
}

public sealed record PlainEvent : EventBase;

[EventName("Ordering.OrderPlaced.v1")]
public record DecoratedEvent : EventBase;

public sealed record DerivedFromDecorated : DecoratedEvent;
