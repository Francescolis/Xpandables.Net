namespace System.Events.Tests;

public sealed class CompositeEventPublisherTests
{
    [Fact]
    public async Task PublishAsync_ShouldPublishToAllPublishers()
    {
        var captured1 = new List<string>();
        var captured2 = new List<string>();
        var publisher1 = new CollectingPublisher(captured1);
        var publisher2 = new CollectingPublisher(captured2);
        var sut = new CompositeEventPublisher([publisher1, publisher2]);

        await sut.PublishAsync(new TestEvent("hello"));

        Assert.Contains("hello", captured1);
        Assert.Contains("hello", captured2);
    }

    [Fact]
    public async Task PublishAsync_ShouldHandleEmptyPublishersList()
    {
        var sut = new CompositeEventPublisher([]);

        await sut.PublishAsync(new TestEvent());
    }

    [Fact]
    public async Task PublishAsync_ShouldFilterOutNestedComposites()
    {
        var captured = new List<string>();
        var inner = new CollectingPublisher(captured);
        var innerComposite = new CompositeEventPublisher([inner]);
        var sut = new CompositeEventPublisher([innerComposite]);

        await sut.PublishAsync(new TestEvent("test"));

        Assert.Empty(captured);
    }

    [Fact]
    public async Task PublishAsync_ShouldThrowOnNullEvent()
    {
        var publisher = new CollectingPublisher([]);
        var sut = new CompositeEventPublisher([publisher]);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.PublishAsync<TestEvent>(null!));
    }

    [Fact]
    public async Task PublishAsync_ShouldThrowOnNullPublishers()
    {
        Assert.Throws<ArgumentNullException>(() => new CompositeEventPublisher(null!));
    }

    [Fact]
    public async Task PublishAsync_ShouldPublishMultipleEvents()
    {
        var captured1 = new List<string>();
        var captured2 = new List<string>();
        var publisher1 = new CollectingPublisher(captured1);
        var publisher2 = new CollectingPublisher(captured2);
        var sut = new CompositeEventPublisher([publisher1, publisher2]);

        await sut.PublishAsync(new TestEvent("first"));
        await sut.PublishAsync(new TestEvent("second"));

        Assert.Equal(2, captured1.Count);
        Assert.Equal(2, captured2.Count);
        Assert.Equal("first", captured1[0]);
        Assert.Equal("second", captured1[1]);
    }

    [Fact]
    public async Task PublishAsync_ShouldPropagateExceptionFromPublisher()
    {
        var failingPublisher = new FailingPublisher();
        var normalPublisher = new CollectingPublisher([]);
        var sut = new CompositeEventPublisher([failingPublisher, normalPublisher]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.PublishAsync(new TestEvent()));
    }

    private sealed record TestEvent(string? Value = null) : EventBase;

    private sealed class CollectingPublisher(List<string> captured) : IEventPublisher
    {
        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent
        {
            if (@event is TestEvent testEvent)
            {
                captured.Add(testEvent.Value!);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FailingPublisher : IEventPublisher
    {
        public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
            where TEvent : class, IEvent =>
            throw new InvalidOperationException("Publisher failure");
    }
}
