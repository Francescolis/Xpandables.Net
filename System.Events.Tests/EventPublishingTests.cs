using System.Events.IntegrationEvents;

using Microsoft.Extensions.DependencyInjection;

using static System.Events.Tests.PublishingTestModel;

namespace System.Events.Tests;

/// <summary>
/// Publishing an event to its handlers.
/// <list type="bullet">
/// <item>Consumers were looked up by the exact event type: a consumer of a base type or of an interface
/// (<c>IEventConsumer&lt;IIntegrationEvent&gt;</c>) was never invoked.</item>
/// <item>The first failing consumer kept the next ones from running, and only one failure was reported — a
/// deferral could hide a genuine error.</item>
/// <item>Subscribers and consumers of one scope ran concurrently, sharing its services.</item>
/// <item>The composite publisher left the publishers it had started unobserved when one threw
/// synchronously, and the others never ran.</item>
/// </list>
/// </summary>
public sealed class EventPublishingTests
{
	[Fact]
	public async Task A_Consumer_Of_An_Interface_Should_Receive_Every_Implementing_Event()
	{
		var journal = new Journal();
		await using ServiceProvider provider = Build(journal, services =>
			services.AddXEventConsumer<IIntegrationEvent, IntegrationJournal>(null));

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new InvoiceIssued());

		Assert.Equal(["integration"], journal.Entries);
	}

	[Fact]
	public async Task Consumers_Of_The_Type_And_Of_Its_Base_Should_Both_Run_Most_Specific_First()
	{
		var journal = new Journal();
		await using ServiceProvider provider = Build(journal, services => services
			.AddXEventConsumer<IIntegrationEvent, IntegrationJournal>(null)
			.AddXEventConsumer<InvoiceIssued, InvoiceJournal>(null));

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new InvoiceIssued());

		Assert.Equal(["invoice", "integration"], journal.Entries);
	}

	[Fact]
	public async Task Every_Consumer_Should_Run_And_Every_Failure_Be_Reported()
	{
		var journal = new Journal();
		await using ServiceProvider provider = Build(journal, services => services
			.AddXEventConsumer<InvoiceIssued, DeferringConsumer>(null)
			.AddXEventConsumer<InvoiceIssued, FailingConsumer>(null)
			.AddXEventConsumer<InvoiceIssued, InvoiceJournal>(null));

		AggregateException failure = await Assert.ThrowsAsync<AggregateException>(() =>
			provider.GetRequiredService<IEventPublisher>().PublishAsync(new InvoiceIssued()));

		Assert.Contains(failure.InnerExceptions, e => e is EventDeferredException);
		Assert.Contains(failure.InnerExceptions, e => e is InvalidOperationException);
		Assert.Equal(["deferring", "failing", "invoice"], journal.Entries);
	}

	[Fact]
	public async Task A_Single_Failure_Should_Keep_Its_Type()
	{
		var journal = new Journal();
		await using ServiceProvider provider = Build(journal, services => services
			.AddXEventConsumer<InvoiceIssued, DeferringConsumer>(null)
			.AddXEventConsumer<InvoiceIssued, InvoiceJournal>(null));

		await Assert.ThrowsAsync<EventDeferredException>(() =>
			provider.GetRequiredService<IEventPublisher>().PublishAsync(new InvoiceIssued()));
	}

	[Fact]
	public async Task Subscribers_And_Consumers_Should_Run_One_After_Another()
	{
		var journal = new Journal();
		await using ServiceProvider provider = Build(journal, services => services
			.AddXEventConsumer<InvoiceIssued, SlowConsumer>(null));

		provider.GetRequiredService<IEventSubscriber>().Subscribe<InvoiceIssued>(async (_, token) =>
		{
			journal.Enter();
			await Task.Delay(30, token);
			journal.Leave();
		});

		await provider.GetRequiredService<IEventPublisher>().PublishAsync(new InvoiceIssued());

		Assert.Equal(1, journal.PeakConcurrency);
	}

	[Fact]
	public void The_Static_Registry_Should_Be_The_Default()
	{
		ServiceProvider provider = new ServiceCollection().AddXEventPublisher().BuildServiceProvider();

		Assert.IsType<StaticEventConsumerRegistry>(provider.GetRequiredService<IEventConsumerRegistry>());
	}

	[Fact]
	public async Task The_Composite_Publisher_Should_Run_Every_Publisher_And_Report_Every_Failure()
	{
		var reached = new List<string>();
		var composite = new CompositeEventPublisher(
		[
			new DelegatePublisher(() => throw new InvalidOperationException("synchronous")),
			new DelegatePublisher(() => { reached.Add("second"); return Task.CompletedTask; }),
			new DelegatePublisher(() => Task.FromException(new TimeoutException("asynchronous")))
		]);

		AggregateException failure = await Assert.ThrowsAsync<AggregateException>(() => composite.PublishAsync(new InvoiceIssued()));

		Assert.Equal(["second"], reached);
		Assert.Equal(2, failure.InnerExceptions.Count);
	}

	private static ServiceProvider Build(Journal journal, Action<IServiceCollection> configure)
	{
		var services = new ServiceCollection();
		services.AddSingleton(journal);
		services.AddXEventPublisher();
		configure(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
	}

	private sealed class DelegatePublisher(Func<Task> publish) : IEventPublisher
	{
		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent => publish();
	}
}

/// <summary>The types used by <see cref="EventPublishingTests"/>.</summary>
public static class PublishingTestModel
{
	public sealed record InvoiceIssued : IntegrationEvent;

	public sealed class Journal
	{
		private readonly List<string> _entries = [];
		private int _running;
		private int _peak;

		public IReadOnlyList<string> Entries
		{
			get
			{
				lock (_entries)
				{
					return [.. _entries];
				}
			}
		}

		public int PeakConcurrency => Volatile.Read(ref _peak);

		public void Write(string entry)
		{
			lock (_entries)
			{
				_entries.Add(entry);
			}
		}

		public void Enter()
		{
			int running = Interlocked.Increment(ref _running);
			int observed;
			while (running > (observed = Volatile.Read(ref _peak)))
			{
				_ = Interlocked.CompareExchange(ref _peak, running, observed);
			}
		}

		public void Leave() => Interlocked.Decrement(ref _running);
	}

	public sealed class IntegrationJournal(Journal journal) : IEventConsumer<IIntegrationEvent>
	{
		public Task ConsumeAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default)
		{
			journal.Write("integration");
			return Task.CompletedTask;
		}
	}

	public sealed class InvoiceJournal(Journal journal) : IEventConsumer<InvoiceIssued>
	{
		public Task ConsumeAsync(InvoiceIssued @event, CancellationToken cancellationToken = default)
		{
			journal.Write("invoice");
			return Task.CompletedTask;
		}
	}

	public sealed class DeferringConsumer(Journal journal) : IEventConsumer<InvoiceIssued>
	{
		public Task ConsumeAsync(InvoiceIssued @event, CancellationToken cancellationToken = default)
		{
			journal.Write("deferring");
			throw new EventDeferredException(@event.EventId, "deferring");
		}
	}

	public sealed class FailingConsumer(Journal journal) : IEventConsumer<InvoiceIssued>
	{
		public Task ConsumeAsync(InvoiceIssued @event, CancellationToken cancellationToken = default)
		{
			journal.Write("failing");
			return Task.FromException(new InvalidOperationException("boom"));
		}
	}

	public sealed class SlowConsumer(Journal journal) : IEventConsumer<InvoiceIssued>
	{
		public async Task ConsumeAsync(InvoiceIssued @event, CancellationToken cancellationToken = default)
		{
			journal.Enter();
			await Task.Delay(30, cancellationToken);
			journal.Leave();
		}
	}
}
