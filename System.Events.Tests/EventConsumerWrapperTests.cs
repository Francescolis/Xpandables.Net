using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

public sealed class EventConsumerWrapperTests
{
    [Fact]
    public async Task EventConsumerWrapper_ShouldConsumeEvent_WithRegisteredHandlers()
    {
        var captured = new List<string>();
		ServiceProvider provider = new ServiceCollection()
            .AddScoped<IEventConsumer<TestEvent>>(_ => new TestConsumer(captured))
            .BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

        await sut.ConsumeAsync(new TestEvent("hello"));

        Assert.Contains("hello", captured);
    }

    [Fact]
    public async Task EventConsumerWrapper_ShouldInvokeAllHandlers()
    {
        var captured = new List<string>();
		ServiceProvider provider = new ServiceCollection()
            .AddScoped<IEventConsumer<TestEvent>>(_ => new TestConsumer(captured))
            .AddScoped<IEventConsumer<TestEvent>>(_ => new TestConsumer(captured))
            .BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

        await sut.ConsumeAsync(new TestEvent("test"));

        Assert.Equal(2, captured.Count);
    }

    [Fact]
    public async Task EventConsumerWrapper_ShouldThrowOnNullEvent()
    {
		ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.ConsumeAsync(null!));
    }

    [Fact]
    public async Task EventConsumerWrapper_ShouldThrowOnInvalidEventType()
    {
		ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

		ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.ConsumeAsync(new WrongEvent()));

        Assert.Contains("Invalid event type", ex.Message);
        Assert.Contains(nameof(TestEvent), ex.Message);
        Assert.Contains(nameof(WrongEvent), ex.Message);
    }

    [Fact]
    public void EventConsumerWrapper_EventType_ShouldReturnCorrectType()
    {
		ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

        Assert.Equal(typeof(TestEvent), sut.EventType);
    }

    [Fact]
    public async Task EventConsumerWrapper_ShouldNotThrow_WhenNoHandlersRegistered()
    {
		ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        var sut = new EventConsumerWrapper<TestEvent>(provider);

        await sut.ConsumeAsync(new TestEvent());
    }

    [Fact]
    public async Task DirectEventConsumerWrapper_ShouldConsumeEvent_WithHandlers()
    {
        var captured = new List<string>();
        var consumer = new TestConsumer(captured);
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>([consumer]);

        await sut.ConsumeAsync(new TestEvent("direct"));

        Assert.Contains("direct", captured);
    }

    [Fact]
    public async Task DirectEventConsumerWrapper_ShouldInvokeAllHandlers()
    {
        var captured1 = new List<string>();
        var captured2 = new List<string>();
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>(
        [
            new TestConsumer(captured1),
            new TestConsumer(captured2)
        ]);

        await sut.ConsumeAsync(new TestEvent("multi"));

        Assert.Contains("multi", captured1);
        Assert.Contains("multi", captured2);
    }

    [Fact]
    public async Task DirectEventConsumerWrapper_ShouldThrowOnNullEvent()
    {
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>([]);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.ConsumeAsync(null!));
    }

    [Fact]
    public async Task DirectEventConsumerWrapper_ShouldThrowOnInvalidEventType()
    {
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>([]);

		ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.ConsumeAsync(new WrongEvent()));

        Assert.Contains("Invalid event type", ex.Message);
    }

    [Fact]
    public void DirectEventConsumerWrapper_EventType_ShouldReturnCorrectType()
    {
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>([]);

        Assert.Equal(typeof(TestEvent), sut.EventType);
    }

    [Fact]
    public async Task DirectEventConsumerWrapper_ShouldNotThrow_WhenNoHandlers()
    {
        var sut = new DirectEventConsumerWrapperAccessor<TestEvent>([]);

        await sut.ConsumeAsync(new TestEvent());
    }

    private sealed record TestEvent(string? Value = null) : EventBase;
    private sealed record WrongEvent : EventBase;

#pragma warning disable XEC001 // private test doubles, registered by hand: the generated registration cannot name them
    private sealed class TestConsumer(List<string> captured) : IEventConsumer<TestEvent>
    {
        public Task ConsumeAsync(TestEvent @event, CancellationToken cancellationToken = default)
        {
            captured.Add(@event.Value!);
            return Task.CompletedTask;
        }
    }
#pragma warning restore XEC001

    private sealed class DirectEventConsumerWrapperAccessor<TEvent>(IEnumerable<IEventConsumer<TEvent>> handlers)
        : IEventConsumerWrapper
        where TEvent : class, IEvent
    {
        public Type EventType => typeof(TEvent);

        public async Task ConsumeAsync(object @event, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(@event);

            if (@event is not TEvent instance)
            {
                throw new ArgumentException(
                    $"Invalid event type. Expected {typeof(TEvent).Name}, but got {@event.GetType().Name}.", nameof(@event));
            }

            foreach (IEventConsumer<TEvent> handler in handlers)
            {
                await handler.ConsumeAsync(instance, cancellationToken).ConfigureAwait(false);
            }
        }

        public Task<IReadOnlyList<Exception>> ConsumeEachAsync(object @event, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Exception>>([]);
    }
}
