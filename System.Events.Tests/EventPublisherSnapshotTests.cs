namespace System.Events.Tests;

/// <summary>The publisher's per-type handler snapshots follow subscribe and unsubscribe.</summary>
public sealed class EventPublisherSnapshotTests
{
	[Fact] // guard: a snapshot must be invalidated
	public async Task SubscribeAfterTheFirstPublish_IsSeen()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		int calls = 0;
		await publisher.PublishAsync(new SnapshotProbe());
		publisher.Subscribe<SnapshotProbe>(_ => calls++);

		await publisher.PublishAsync(new SnapshotProbe());

		Assert.Equal(1, calls);
	}

	[Fact] // guard
	public async Task UnsubscribeAfterTheFirstPublish_IsNotCalled()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		int calls = 0;
		Action<SnapshotProbe> handler = _ => calls++;
		publisher.Subscribe(handler);
		await publisher.PublishAsync(new SnapshotProbe());
		publisher.Unsubscribe(handler);

		await publisher.PublishAsync(new SnapshotProbe());

		Assert.Equal(1, calls);
	}

	[Fact] // guard
	public async Task ConcurrentSubscribeAndPublish_NeverThrows()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
		Task churn = Task.Run(() =>
		{
			while (!stop.IsCancellationRequested)
			{
				Action<SnapshotProbe> handler = _ => { };
				publisher.Subscribe(handler);
				publisher.Unsubscribe(handler);
			}
		});

		while (!stop.IsCancellationRequested)
		{
			await publisher.PublishAsync(new SnapshotProbe());
		}

		await churn;
	}

	[Fact] // guard: a change reaches the cached snapshots of the types derived from the subscribed one
	public async Task SubscribeToABaseType_AfterPublishingADerivedEvent_IsSeen()
	{
		using var publisher = new EventPublisherSubscriber(new DynamicEventConsumerRegistry());
		int calls = 0;
		await publisher.PublishAsync(new DerivedEvent());
		publisher.Subscribe<BaseEvent>(_ => calls++);
		publisher.Subscribe<SnapshotProbe>(_ => { });   // unrelated: leaves the DerivedEvent snapshot as it is

		await publisher.PublishAsync(new DerivedEvent());

		Assert.Equal(1, calls);
	}

	private sealed record SnapshotProbe : EventBase;
}
