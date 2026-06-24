namespace System.Events.Tests;

public sealed class IEventPublisherExtensionsTests
{
    [Fact]
    public async Task PublishAsync_Enumerable_ShouldPublishAllEvents()
    {
        var publisher = new CollectingPublisher();
        var events = new IEvent[] { new TestEvent("a"), new TestEvent("b"), new TestEvent("c") };

        await publisher.PublishAsync(events);

        Assert.Equal(3, publisher.Published.Count);
    }

    [Fact]
    public async Task PublishAsync_Enumerable_ShouldPublishInCorrectOrder()
    {
        var publisher = new CollectingPublisher();
        var events = new IEvent[] { new TestEvent("first"), new TestEvent("second") };

        await publisher.PublishAsync(events);

        Assert.Equal("first", ((TestEvent)publisher.Published[0]).Value);
        Assert.Equal("second", ((TestEvent)publisher.Published[1]).Value);
    }

    [Fact]
    public async Task PublishAsync_Enumerable_ShouldThrowOnNullEvents()
    {
        var publisher = new CollectingPublisher();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            publisher.PublishAsync((IEnumerable<IEvent>)null!));
    }

    [Fact]
    public async Task PublishAsync_Enumerable_ShouldHandleEmptyCollection()
    {
        var publisher = new CollectingPublisher();

        await publisher.PublishAsync([]);

        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PublishAsync_Enumerable_ShouldThrowInvalidOperation_WhenAnyEventFails()
    {
        var publisher = new FailingOnSecondPublisher();

        var events = new IEvent[] { new TestEvent("ok"), new TestEvent("fail"), new TestEvent("ok2") };

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            publisher.PublishAsync(events));

        Assert.Contains("Unable to publish the events", ex.Message);
    }

    [Fact]
    public async Task PublishAsync_Enumerable_ShouldNotSwallowInvalidOperationException()
    {
        var publisher = new InvalidOperationPublisher();

        var events = new IEvent[] { new TestEvent("fail") };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            publisher.PublishAsync(events));
    }

    private sealed record TestEvent(string? Value = null) : EventBase;

    private sealed class CollectingPublisher : IEventPublisher
    {
        public List<IEvent> Published { get; } = [];

        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent
        {
            Published.Add(@event);
            return Task.CompletedTask;
        }
    }

    private sealed class FailingOnSecondPublisher : IEventPublisher
    {
        private int _callCount;

        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent
        {
            int call = Interlocked.Increment(ref _callCount);
            if (call == 2)
            {
                throw new TimeoutException("Simulated failure");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class InvalidOperationPublisher : IEventPublisher
    {
        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent =>
            throw new InvalidOperationException("Simulated invalid operation");
    }
}
