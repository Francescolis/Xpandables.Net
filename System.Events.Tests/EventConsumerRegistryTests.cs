using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

public sealed class EventConsumerRegistryTests
{
    [Fact]
    public void StaticEventConsumerRegistry_TryGetWrapper_ShouldReturnWrapper_WhenRegistered()
    {
		ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<TestEvent>())
            .BuildServiceProvider();
        var sut = new StaticEventConsumerRegistry(provider);

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out IEventConsumerWrapper? wrapper));
        Assert.IsType<TestWrapper<TestEvent>>(wrapper);
    }

    [Fact]
    public void StaticEventConsumerRegistry_TryGetWrapper_ShouldReturnFalse_WhenNotRegistered()
    {
		ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<TestEvent>())
            .BuildServiceProvider();
        var sut = new StaticEventConsumerRegistry(provider);

        Assert.False(sut.TryGetWrapper(typeof(OtherEvent), out _));
    }

    [Fact]
    public void StaticEventConsumerRegistry_TryGetWrapper_ShouldReturnCorrectType()
    {
		ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<TestEvent>())
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<OtherEvent>())
            .BuildServiceProvider();
        var sut = new StaticEventConsumerRegistry(provider);

        Assert.True(sut.TryGetWrapper(typeof(OtherEvent), out IEventConsumerWrapper? wrapper));
        Assert.Equal(typeof(OtherEvent), wrapper!.EventType);
    }

    [Fact]
    public void DynamicEventConsumerRegistry_Register_ShouldMakeWrapperAvailable()
    {
        var sut = new DynamicEventConsumerRegistry();
        sut.Register(new[] { new TestEventConsumer() });

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out IEventConsumerWrapper? wrapper));
        Assert.Equal(typeof(TestEvent), wrapper!.EventType);
    }

    [Fact]
    public void DynamicEventConsumerRegistry_Register_ShouldOverwriteExisting()
    {
        var sut = new DynamicEventConsumerRegistry();
        sut.Register(new[] { new TestEventConsumer() });
        sut.Register(new IEventConsumer<TestEvent>[] { new AnotherTestConsumer() });

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out _));
    }

    [Fact]
    public void DynamicEventConsumerRegistry_Unregister_ShouldRemoveWrapper()
    {
        var sut = new DynamicEventConsumerRegistry();
        sut.Register(new[] { new TestEventConsumer() });

        Assert.True(sut.Unregister<TestEvent>());
        Assert.False(sut.TryGetWrapper(typeof(TestEvent), out _));
    }

    [Fact]
    public void DynamicEventConsumerRegistry_Unregister_ShouldReturnFalse_WhenNotRegistered()
    {
        var sut = new DynamicEventConsumerRegistry();

        Assert.False(sut.Unregister<TestEvent>());
    }

    [Fact]
    public void DynamicEventConsumerRegistry_TryGetWrapper_ShouldReturnFalse_WhenNotRegistered()
    {
        var sut = new DynamicEventConsumerRegistry();

        Assert.False(sut.TryGetWrapper(typeof(TestEvent), out _));
    }

    [Fact]
    public void DynamicEventConsumerRegistry_ShouldSupportMultipleTypes()
    {
        var sut = new DynamicEventConsumerRegistry();
        sut.Register<TestEvent>(new[] { new TestEventConsumer() });
        sut.Register<OtherEvent>(new IEventConsumer<OtherEvent>[] { new OtherEventConsumer() });

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out _));
        Assert.True(sut.TryGetWrapper(typeof(OtherEvent), out _));
    }

    [Fact]
    public void CompositeEventConsumerRegistry_ShouldPreferDynamic_WhenBothRegistered()
    {
		ServiceProvider staticProvider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<TestEvent>())
            .BuildServiceProvider();
        var staticRegistry = new StaticEventConsumerRegistry(staticProvider);
        var dynamicRegistry = new DynamicEventConsumerRegistry();
        dynamicRegistry.Register(new IEventConsumer<TestEvent>[] { new AnotherTestConsumer() });
        var sut = new CompositeEventConsumerRegistry(staticRegistry, dynamicRegistry);

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out IEventConsumerWrapper? wrapper));
    }

    [Fact]
    public void CompositeEventConsumerRegistry_ShouldFallbackToStatic()
    {
		ServiceProvider staticProvider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<TestEvent>())
            .BuildServiceProvider();
        var staticRegistry = new StaticEventConsumerRegistry(staticProvider);
        var dynamicRegistry = new DynamicEventConsumerRegistry();
        var sut = new CompositeEventConsumerRegistry(staticRegistry, dynamicRegistry);

        Assert.True(sut.TryGetWrapper(typeof(TestEvent), out IEventConsumerWrapper? wrapper));
        Assert.IsType<TestWrapper<TestEvent>>(wrapper);
    }

    [Fact]
    public void CompositeEventConsumerRegistry_ShouldReturnFalse_WhenNotInEither()
    {
		ServiceProvider staticProvider = new ServiceCollection().BuildServiceProvider();
        var staticRegistry = new StaticEventConsumerRegistry(staticProvider);
        var dynamicRegistry = new DynamicEventConsumerRegistry();
        var sut = new CompositeEventConsumerRegistry(staticRegistry, dynamicRegistry);

        Assert.False(sut.TryGetWrapper(typeof(TestEvent), out _));
    }

    [Fact]
    public void Dynamic_GetWrappers_IsPolymorphic()
    {
        var sut = new DynamicEventConsumerRegistry();
        sut.Register<RegistryBaseEvent>([]);

        Assert.Single(((IEventConsumerRegistry)sut).GetWrappers(typeof(RegistryDerivedEvent)));
    }

    [Fact] // the composite cache must see a later registration
    public void Composite_SeesARegistrationAfterTheFirstLookup()
    {
        var dynamicRegistry = new DynamicEventConsumerRegistry();
        var sut = new CompositeEventConsumerRegistry(
            new StaticEventConsumerRegistry(new ServiceCollection().BuildServiceProvider()), dynamicRegistry);
        Assert.Empty(sut.GetWrappers(typeof(RegistryDerivedEvent)));

        dynamicRegistry.Register<RegistryDerivedEvent>([]);

        Assert.Single(sut.GetWrappers(typeof(RegistryDerivedEvent)));
    }

    [Fact]
    public async Task Dynamic_ConcurrentLookup_NeverKeepsAStaleList()
    {
        var sut = new DynamicEventConsumerRegistry();
        IEventConsumerRegistry registry = sut;
        using var stop = new CancellationTokenSource();
        Task reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _ = registry.GetWrappers(typeof(RegistryDerivedEvent));
            }
        });

        try
        {
            for (int i = 0; i < 20_000; i++)
            {
                sut.Register<RegistryBaseEvent>([]);
                Assert.Single(registry.GetWrappers(typeof(RegistryDerivedEvent)));
                sut.Unregister<RegistryBaseEvent>();
                Assert.Empty(registry.GetWrappers(typeof(RegistryDerivedEvent)));
            }
        }
        finally
        {
            await stop.CancelAsync();
            await reader;
        }
    }

    [Fact]
    public void Composite_OrdersMostDerivedFirst_AcrossBothRegistries()
    {
        ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IEventConsumerWrapper>(new TestWrapper<RegistryDerivedEvent>())
            .BuildServiceProvider();
        var dynamicRegistry = new DynamicEventConsumerRegistry();
        dynamicRegistry.Register<RegistryBaseEvent>([]);
        var sut = new CompositeEventConsumerRegistry(new StaticEventConsumerRegistry(provider), dynamicRegistry);

        Type[] order = [.. sut.GetWrappers(typeof(RegistryDerivedEvent)).Select(wrapper => wrapper.EventType)];

        Assert.Equal([typeof(RegistryDerivedEvent), typeof(RegistryBaseEvent)], order);
    }

    private record RegistryBaseEvent : EventBase;
    private sealed record RegistryDerivedEvent : RegistryBaseEvent;
    private sealed record TestEvent : EventBase;
    private sealed record OtherEvent : EventBase;

#pragma warning disable XEC001 // private test doubles, registered by hand: the generated registration cannot name them
    private sealed class TestEventConsumer : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class AnotherTestConsumer : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class OtherEventConsumer : IEventConsumer<OtherEvent>
    {
        public Task ConsumeAsync(OtherEvent @event, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
#pragma warning restore XEC001

    private sealed class TestWrapper<TEvent> : IEventConsumerWrapper
        where TEvent : class, IEvent
    {
        public Type EventType => typeof(TEvent);

        public Task ConsumeAsync(object @event, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<Exception>> ConsumeEachAsync(object @event, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Exception>>([]);
    }
}
