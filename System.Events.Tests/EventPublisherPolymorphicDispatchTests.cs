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
/// Covers dispatch when the publish-site type argument differs from the event's runtime type.
/// </summary>
/// <remarks>
/// Handlers are keyed by the type they subscribed to, but lookup used the event's runtime type. Two symmetric
/// defects followed: a subscriber registered against a base type was never invoked for a derived instance, and
/// when the lookup did find handlers they were cast to the publish site's type argument, throwing
/// <see cref="InvalidCastException"/> whenever the two differed. <c>AggregateStore</c> publishes as
/// <c>IDomainEvent</c>, so this path is live.
/// </remarks>
public sealed class EventPublisherPolymorphicDispatchTests
{
    private static EventPublisherSubscriber CreateSut() =>
        new(new NoWrapperRegistry());

    [Fact]
    public async Task PublishAsync_DerivedInstanceAsBaseType_InvokesDerivedSubscriber()
    {
        using EventPublisherSubscriber sut = CreateSut();

        var received = new List<DerivedEvent>();
        sut.Subscribe<DerivedEvent>(received.Add);

        // Published through the base type argument, carrying a derived instance.
        await sut.PublishAsync<BaseEvent>(new DerivedEvent());

        Assert.Single(received);
    }

    [Fact]
    public async Task PublishAsync_DerivedInstance_InvokesBaseTypeSubscriber()
    {
        using EventPublisherSubscriber sut = CreateSut();

        var received = new List<BaseEvent>();
        sut.Subscribe<BaseEvent>(received.Add);

        await sut.PublishAsync(new DerivedEvent());

        Assert.Single(received);
    }

    [Fact]
    public async Task PublishAsync_DerivedInstance_InvokesBothBaseAndDerivedSubscribers()
    {
        using EventPublisherSubscriber sut = CreateSut();

        int baseCount = 0;
        int derivedCount = 0;

        sut.Subscribe<BaseEvent>(_ => baseCount++);
        sut.Subscribe<DerivedEvent>(_ => derivedCount++);

        await sut.PublishAsync(new DerivedEvent());

        Assert.Equal(1, baseCount);
        Assert.Equal(1, derivedCount);
    }

    [Fact]
    public async Task PublishAsync_BaseInstance_DoesNotInvokeDerivedSubscriber()
    {
        using EventPublisherSubscriber sut = CreateSut();

        int derivedCount = 0;
        sut.Subscribe<DerivedEvent>(_ => derivedCount++);

        await sut.PublishAsync(new BaseEvent());

        Assert.Equal(0, derivedCount);
    }

    [Fact]
    public async Task PublishAsync_InterfaceSubscriber_IsInvokedForImplementingEvent()
    {
        using EventPublisherSubscriber sut = CreateSut();

        int count = 0;
        sut.Subscribe<IAuditableEvent>((_, _) => { count++; return Task.CompletedTask; });

        await sut.PublishAsync(new AuditableEvent());

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task PublishAsync_AsyncAndConsumerHandlers_AreAlsoDispatchedPolymorphically()
    {
        using EventPublisherSubscriber sut = CreateSut();

        int asyncCount = 0;
        var consumer = new CountingConsumer();

        sut.Subscribe<BaseEvent>((_, _) => { asyncCount++; return Task.CompletedTask; });
        sut.Subscribe<BaseEvent>(consumer);

        await sut.PublishAsync(new DerivedEvent());

        Assert.Equal(1, asyncCount);
        Assert.Equal(1, consumer.Count);
    }

    [Fact]
    public async Task Unsubscribe_StillRemovesAPolymorphicallyDispatchedHandler()
    {
        using EventPublisherSubscriber sut = CreateSut();

        int count = 0;
        void Handler(BaseEvent _) => count++;

        sut.Subscribe<BaseEvent>(Handler);
        Assert.True(sut.Unsubscribe<BaseEvent>(Handler));

        await sut.PublishAsync(new DerivedEvent());

        Assert.Equal(0, count);
    }

#pragma warning disable XEC001 // private test doubles, registered by hand: the generated registration cannot name them
    private sealed class CountingConsumer : IEventConsumer<BaseEvent>
    {
        public int Count { get; private set; }

        public Task ConsumeAsync(BaseEvent @event, CancellationToken cancellationToken = default)
        {
            Count++;
            return Task.CompletedTask;
        }
    }
#pragma warning restore XEC001

    private sealed class NoWrapperRegistry : IEventConsumerRegistry
    {
        public bool TryGetWrapper(
            Type eventType,
            [Diagnostics.CodeAnalysis.NotNullWhen(true)] out IEventConsumerWrapper? wrapper)
        {
            wrapper = null;
            return false;
        }
    }
}

public record BaseEvent : EventBase;

public sealed record DerivedEvent : BaseEvent;

public interface IAuditableEvent : IEvent;

public sealed record AuditableEvent : EventBase, IAuditableEvent;
