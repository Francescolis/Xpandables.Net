using System.Events.IntegrationEvents;

namespace System.Events.Tests;

public sealed class EventBusPublisherTests
{
    [Fact]
    public async Task PublishAsync_ShouldPublishIntegrationEvent()
    {
        var bus = new CollectingBus();
        var sut = new EventBusPublisher(bus);

        await sut.PublishAsync(new TestIntegrationEvent());

        Assert.Single(bus.Published);
    }

    [Fact]
    public async Task PublishAsync_ShouldThrow_WhenEventIsNotIntegrationEvent()
    {
        var bus = new CollectingBus();
        var sut = new EventBusPublisher(bus);

		InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.PublishAsync(new NonIntegrationEvent()));

        Assert.Contains("EventBusPublisher", ex.Message);
        Assert.Contains("IIntegrationEvent", ex.Message);
    }

    [Fact]
    public async Task PublishAsync_ShouldThrowOnNullEvent()
    {
        var bus = new CollectingBus();
        var sut = new EventBusPublisher(bus);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.PublishAsync<TestIntegrationEvent>(null!));
    }

    [Fact]
    public async Task PublishAsync_ShouldThrowOnNullBus()
    {
        Assert.Throws<ArgumentNullException>(() => new EventBusPublisher(null!));
    }

    [Fact]
    public async Task PublishAsync_ShouldPassCorrectEventToBus()
    {
        var bus = new CollectingBus();
        var sut = new EventBusPublisher(bus);
        var expected = new TestIntegrationEvent();

        await sut.PublishAsync(expected);

        Assert.Same(expected, bus.Published[0]);
    }

    [Fact]
    public async Task PublishAsync_ShouldPreserveCancellationToken()
    {
        var bus = new CollectingBus();
        var sut = new EventBusPublisher(bus);
        using var cts = new CancellationTokenSource();

        await sut.PublishAsync(new TestIntegrationEvent(), cts.Token);

        Assert.Equal(cts.Token, bus.ReceivedToken);
    }

    private sealed record NonIntegrationEvent : EventBase;

    private sealed record TestIntegrationEvent : IntegrationEvent;

    private sealed class CollectingBus : IEventBus
    {
        public List<IIntegrationEvent> Published { get; } = [];
        public CancellationToken ReceivedToken { get; private set; }

        public Task PublishAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
        {
            Published.Add(@event);
            ReceivedToken = cancellationToken;
            return Task.CompletedTask;
        }
    }
}
