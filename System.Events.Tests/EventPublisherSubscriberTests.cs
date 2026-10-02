using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

public sealed class EventPublisherSubscriberTests
{
    [Fact]
    public async Task PublishAsync_ShouldInvokeSyncHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        string? captured = null;
        sut.Subscribe<TestEvent>(e => captured = e.Value);

        await sut.PublishAsync(new TestEvent("hello"));

        Assert.Equal("hello", captured);
    }

    [Fact]
    public async Task PublishAsync_ShouldInvokeAsyncHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        string? captured = null;
        sut.Subscribe<TestEvent>(async (e, ct) =>
        {
            await Task.Yield();
            captured = e.Value;
        });

        await sut.PublishAsync(new TestEvent("world"));

        Assert.Equal("world", captured);
    }

    [Fact]
    public async Task PublishAsync_ShouldInvokeServiceHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var captured = new List<string>();
        sut.Subscribe(new ListConsumer(captured));

        await sut.PublishAsync(new TestEvent("service"));

        Assert.Contains("service", captured);
    }

    [Fact]
    public async Task PublishAsync_ShouldInvokeAllHandlerTypes()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var bag = new ConcurrentBag<string>();

        sut.Subscribe<TestEvent>(_ => bag.Add("sync"));
        sut.Subscribe<TestEvent>(async (_, _) =>
        {
            await Task.Yield();
            bag.Add("async");
        });
        sut.Subscribe(new BagConsumer(bag));

        await sut.PublishAsync(new TestEvent());

        Assert.Contains("sync", bag);
        Assert.Contains("async", bag);
        Assert.Contains("service", bag);
    }

    [Fact]
    public async Task SubscribeDisposable_Sync_ShouldUnsubscribeWhenDisposed()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
		IDisposable token = sut.SubscribeDisposable<TestEvent>(_ => count++);

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        token.Dispose();

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task SubscribeDisposable_Sync_ShouldBeIdempotent()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
		IDisposable token = sut.SubscribeDisposable<TestEvent>(_ => count++);

        token.Dispose();
        token.Dispose();

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task SubscribeDisposable_Async_ShouldUnsubscribeWhenDisposed()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
		IDisposable token = sut.SubscribeDisposable<TestEvent>(async (_, _) =>
        {
            await Task.Yield();
            count++;
        });

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        token.Dispose();

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task SubscribeDisposable_Service_ShouldUnsubscribeWhenDisposed()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
        var consumer = new CountingConsumer(() => count++);
		IDisposable token = sut.SubscribeDisposable(consumer);

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        token.Dispose();

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Unsubscribe_Sync_ShouldRemoveHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
        Action<TestEvent> handler = _ => count++;
        sut.Subscribe(handler);

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        Assert.True(sut.Unsubscribe(handler));

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Unsubscribe_Sync_ShouldReturnFalse_WhenNotSubscribed()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        Action<TestEvent> handler = _ => { };

        Assert.False(sut.Unsubscribe(handler));
    }

    [Fact]
    public async Task Unsubscribe_Async_ShouldRemoveHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
        Func<TestEvent, CancellationToken, Task> handler = async (_, _) =>
        {
            await Task.Yield();
            count++;
        };
        sut.Subscribe(handler);

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        Assert.True(sut.Unsubscribe(handler));

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Unsubscribe_Service_ShouldRemoveHandler()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var count = 0;
        var consumer = new CountingConsumer(() => count++);
        sut.Subscribe(consumer);

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);

        Assert.True(sut.Unsubscribe(consumer));

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task PublishAsync_ShouldInvokeMultipleSyncHandlers()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        var results = new ConcurrentBag<string>();

        sut.Subscribe<TestEvent>(_ => results.Add("handler1"));
        sut.Subscribe<TestEvent>(_ => results.Add("handler2"));

        await sut.PublishAsync(new TestEvent());

        Assert.Equal(2, results.Count);
        Assert.Contains("handler1", results);
        Assert.Contains("handler2", results);
    }

    [Fact]
    public async Task PublishAsync_ShouldNotThrow_WhenNoHandlers()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);

        await sut.PublishAsync(new TestEvent());
    }

    [Fact]
    public async Task PublishAsync_ShouldThrowOnNullEvent()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.PublishAsync<TestEvent>(null!));
    }

    [Fact]
    public async Task Dispose_ShouldClearAllSubscribers()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        var sut = new EventPublisherSubscriber(registry);
        var count = 0;
        sut.Subscribe<TestEvent>(_ => count++);

        sut.Dispose();

        await sut.PublishAsync(new TestEvent());
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task HandlerException_ShouldPropagateException()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);

        sut.Subscribe<TestEvent>(_ => throw new InvalidOperationException("fail"));

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.PublishAsync(new TestEvent()));

        Assert.Equal("fail", ex.Message);
    }

    [Fact]
    public async Task Subscribe_ShouldSupportMultipleEventTypes()
    {
        var registry = new StaticEventConsumerRegistry(CreateEmptyProvider());
        using var sut = new EventPublisherSubscriber(registry);
        string? captured1 = null;
        string? captured2 = null;

        sut.Subscribe<EventA>(e => captured1 = e.Value);
        sut.Subscribe<EventB>(e => captured2 = e.Value);

        await sut.PublishAsync(new EventA("a"));
        Assert.Equal("a", captured1);
        Assert.Null(captured2);

        await sut.PublishAsync(new EventB("b"));
        Assert.Equal("b", captured2);
    }

    private static IServiceProvider CreateEmptyProvider() =>
        new ServiceCollection().BuildServiceProvider();

    private sealed record TestEvent(string? Value = null) : EventBase;
    private sealed record EventA(string Value) : EventBase;
    private sealed record EventB(string Value) : EventBase;

#pragma warning disable XEC001 // private test doubles, registered by hand: the generated registration cannot name them
    private sealed class ListConsumer(List<string> captured) : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default)
        {
            captured.Add(@event.Value!);
            return Task.CompletedTask;
        }
    }

    private sealed class BagConsumer(ConcurrentBag<string> bag) : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default)
        {
            bag.Add("service");
            return Task.CompletedTask;
        }
    }

    private sealed class CountingConsumer(Func<int> onConsume) : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default)
        {
            onConsume();
            return Task.CompletedTask;
        }
    }
#pragma warning restore XEC001
}
