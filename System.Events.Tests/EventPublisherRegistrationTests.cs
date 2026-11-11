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
public sealed class EventPublisherRegistrationTests
{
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

        public Task<bool> ScheduleAsync(CancellationToken cancellationToken = default, CancellationToken stoppingToken = default) => Task.FromResult(false);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}
