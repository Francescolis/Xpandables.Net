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

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// Covers the dependency-injection wiring of the event publishers.
/// </summary>
/// <remarks>
/// A composite whose implementation factory enumerated <c>IEnumerable&lt;IEventPublisher&gt;</c> while registered as
/// <c>IEventPublisher</c> would overflow the stack on resolve (MS.DI does not detect cycles through an implementation
/// factory): such a failure crashes the test host rather than failing an assertion.
/// </remarks>
public sealed class EventPublisherRegistrationTests
{
    private sealed class StubEventBus : IEventBus
    {
        public List<IIntegrationEvent> Published { get; } = [];

        public Task PublishAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
        {
            Published.Add(@event);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void AddXCompositeEventPublisher_ResolvesWithoutRecursion()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddXCompositeEventPublisher();

        using ServiceProvider provider = services.BuildServiceProvider();

        IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();

        Assert.IsType<CompositeEventPublisher>(publisher);
    }

    [Fact]
    public void AddXCompositeEventPublisher_WithoutEventBus_OmitsBusPublisher()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddXCompositeEventPublisher();

        using ServiceProvider provider = services.BuildServiceProvider();

        // EventBusPublisher cannot be constructed without an IEventBus. Including it unconditionally
        // would make the whole IEventPublisher resolution throw.
        IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();

        Assert.IsType<CompositeEventPublisher>(publisher);
    }

    [Fact]
    public async Task AddXCompositeEventPublisher_WithEventBus_FansOutToTheBus()
    {
        var bus = new StubEventBus();

        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddSingleton<IEventBus>(bus);
        services.AddXCompositeEventPublisher();

        using ServiceProvider provider = services.BuildServiceProvider();

        IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();
        await publisher.PublishAsync(new TestIntegrationEvent());

        Assert.Single(bus.Published);
    }

    [Fact]
    public void AddXEventPublisher_ResolvesSubscriberEvenWhenACompositeIsRegistered()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddXCompositeEventPublisher();

        using ServiceProvider provider = services.BuildServiceProvider();

        // Casting IEventPublisher to EventPublisherSubscriber would throw InvalidCastException once the composite wins.
        IEventSubscriber subscriber = provider.GetRequiredService<IEventSubscriber>();

        Assert.IsType<EventPublisherSubscriber>(subscriber);
    }

    [Fact]
    public void AddXEventPublisher_PublisherAndSubscriberAreTheSameInstance()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();

        using ServiceProvider provider = services.BuildServiceProvider();

        IEventPublisher publisher = provider.GetRequiredService<IEventPublisher>();
        IEventSubscriber subscriber = provider.GetRequiredService<IEventSubscriber>();

        Assert.Same(publisher, subscriber);
    }

    [Fact]
    public void AddXEventPublisher_Twice_RegistersOneSubscriberAndOneRegistry()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddXEventPublisher();

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventSubscriber));
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEventConsumerRegistry));
    }

    [Fact]
    public void AddXEventPublisher_KeepsAnEarlierRegistry()
    {
        var registry = new DynamicEventConsumerRegistry();
        var services = new ServiceCollection();
        services.AddSingleton<IEventConsumerRegistry>(registry);
        services.AddXEventPublisher(EventRegistryMode.Static);

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(registry, provider.GetRequiredService<IEventConsumerRegistry>());
    }

    [Fact]
    public void AddXEventPublisher_AgainWithAnotherRegistryMode_Throws()
    {
        var services = new ServiceCollection();
        services.AddXEventPublisher();
        services.AddXEventPublisher(EventRegistryMode.Static);

        Assert.Throws<InvalidOperationException>(() => services.AddXEventPublisher(EventRegistryMode.Dynamic));
    }

    [Fact]
    public void AddXHostedScheduler_Twice_KeepsTheFirstSchedulerAndOneHostedService()
    {
        var services = new ServiceCollection();
        services.AddXHostedScheduler<IdleHostedScheduler>();
        services.AddXHostedScheduler();

        Assert.Equal(
            typeof(IdleHostedScheduler),
            Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IHostedScheduler)).ImplementationType);
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService));
    }

    private sealed class IdleHostedScheduler : IHostedScheduler
    {
        public int ConsecutiveFailures => 0;

        public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }

    private sealed record TestIntegrationEvent : IntegrationEvent;
}
