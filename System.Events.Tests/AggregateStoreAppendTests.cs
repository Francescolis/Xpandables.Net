using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>
/// Pins the transactional behaviour of <see cref="AggregateStore{TAggregate}"/>.
/// <list type="bullet">
/// <item>Uncommitted events were dequeued before the transaction started, so an append that failed and
/// was retried on the same aggregate reported success with nothing written.</item>
/// <item>The overload taking integration events drained the pending buffer before publishing the
/// domain events, so integration events added by domain handlers were never written.</item>
/// <item>The rollback used the caller's token: a cancelled request replaced the original exception
/// with an <see cref="OperationCanceledException"/>.</item>
/// <item>The store always began its own transaction, so a caller that had already opened one (the
/// unit-of-work pipeline behavior) failed with "a transaction is already active".</item>
/// <item>Aggregate handlers were invoked through <c>DynamicInvoke</c>, which wrapped every exception
/// in <see cref="Reflection.TargetInvocationException"/>.</item>
/// </list>
/// </summary>
public sealed class AggregateStoreAppendTests
{
	[Fact]
	public async Task Failed_Append_Should_Keep_Uncommitted_Events_So_A_Retry_Writes_Them()
	{
		var harness = new Harness();
		harness.EventStore.FailuresBeforeSuccess = 1;
		Counter counter = Counter.Start(Guid.CreateVersion7());
		counter.Increment();

		await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Store.AppendAsync(counter));
		Assert.Equal(2, counter.GetUncommittedEvents().Count);
		Assert.True(harness.UnitOfWork.LastTransaction!.IsRolledBack);

		AppendResult result = await harness.Store.AppendAsync(counter);

		Assert.Equal(2, result.EventIds.Count);
		Assert.Equal(2, harness.EventStore.Appended.Count);
		Assert.Empty(counter.GetUncommittedEvents());
	}

	[Fact]
	public async Task Integration_Events_Added_By_Domain_Handlers_Should_Be_Written_With_Explicit_Ones()
	{
		var harness = new Harness();
		harness.Publisher.OnPublish = _ => harness.Pending.Add(new CounterIntegrationEvent { EventId = Guid.CreateVersion7() });
		Counter counter = Counter.Start(Guid.CreateVersion7());
		var explicitEvent = new CounterIntegrationEvent { EventId = Guid.CreateVersion7() };

		await harness.Store.AppendAsync(counter, [explicitEvent]);

		Assert.Equal(2, harness.Outbox.Enqueued.Count);
		Assert.Contains(harness.Outbox.Enqueued, e => e.EventId == explicitEvent.EventId);
	}

	[Fact]
	public async Task Append_With_No_Integration_Events_At_All_Should_Not_Touch_The_Outbox()
	{
		var harness = new Harness();
		Counter counter = Counter.Start(Guid.CreateVersion7());

		await harness.Store.AppendAsync(counter, []);

		Assert.Empty(harness.Outbox.Enqueued);
		Assert.Equal(0, harness.Trigger.Signals);
	}

	[Fact]
	public async Task Rollback_Should_Not_Replace_The_Original_Exception_When_The_Caller_Cancelled()
	{
		var harness = new Harness();
		using var cancellation = new CancellationTokenSource();
		harness.EventStore.OnAppend = () =>
		{
			cancellation.Cancel();
			throw new InvalidOperationException("append failed");
		};
		Counter counter = Counter.Start(Guid.CreateVersion7());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => harness.Store.AppendAsync(counter, cancellation.Token));

		Assert.Equal("append failed", exception.Message);
		Assert.True(harness.UnitOfWork.LastTransaction!.IsRolledBack);
	}

	[Fact]
	public async Task Append_Should_Join_A_Transaction_The_Caller_Already_Opened()
	{
		var harness = new Harness();
		IDataTransaction outer = await harness.UnitOfWork.BeginTransactionAsync();
		Counter counter = Counter.Start(Guid.CreateVersion7());

		await harness.Store.AppendAsync(counter);

		Assert.Equal(1, harness.UnitOfWork.TransactionsBegun);
		Assert.False(outer.IsCompleted);
		Assert.Single(harness.EventStore.Appended);
		Assert.Empty(counter.GetUncommittedEvents());
	}

	[Fact]
	public void Aggregate_Handler_Exceptions_Should_Keep_Their_Type()
	{
		Counter counter = Counter.Start(Guid.CreateVersion7());

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(counter.Explode);
		Assert.Equal("boom", exception.Message);
	}

	[Fact]
	public void Duplicate_Events_In_One_Unit_Should_Be_Ignored()
	{
		Counter counter = Counter.Start(Guid.CreateVersion7());
		var increment = new Incremented { EventId = Guid.CreateVersion7(), StreamId = counter.StreamId };

		counter.Apply(increment);
		counter.Apply(increment);

		Assert.Equal(2, counter.GetUncommittedEvents().Count);
		Assert.Equal(1, counter.Value);
	}

	// ──────────────────────────────────────────────

	private sealed record Started : DomainEvent;

	private sealed record Incremented : DomainEvent;

	private sealed record Exploded : DomainEvent;

	private sealed record CounterIntegrationEvent : IntegrationEvent;

	private sealed class Counter : Aggregate, IAggregateFactory<Counter>
	{
		public Counter()
		{
			On<Started>(_ => { });
			On<Incremented>(_ => Value++);
			On<Exploded>(_ => throw new InvalidOperationException("boom"));
		}

		public int Value { get; private set; }

		public static Counter Create(CreateArgs args) => new();

		public static Counter Start(Guid id)
		{
			var counter = new Counter();
			counter.AppendEvent(new Started { EventId = Guid.CreateVersion7(), StreamId = id });
			return counter;
		}

		public void Increment() => AppendEvent(new Incremented { EventId = Guid.CreateVersion7(), StreamId = StreamId });

		public void Apply(Incremented @event) => AppendEvent(@event);

		public void Explode() => AppendEvent(new Exploded { EventId = Guid.CreateVersion7(), StreamId = StreamId });
	}

	private sealed class Harness
	{
		public Harness()
		{
			Store = new AggregateStore<Counter>(
				EventStore,
				new PassThroughEnricher(),
				Options.Create(new SnapshotOptions { IsSnapshotEnabled = false }),
				Outbox,
				Publisher,
				UnitOfWork,
				Pending,
				Trigger);
		}

		public FakeEventStore EventStore { get; } = new();
		public FakeOutbox Outbox { get; } = new();
		public FakePublisher Publisher { get; } = new();
		public FakeUnitOfWork UnitOfWork { get; } = new();
		public PendingIntegrationEvents Pending { get; } = new();
		public FakeTrigger Trigger { get; } = new();
		public AggregateStore<Counter> Store { get; }
	}

	private sealed class PassThroughEnricher : IDomainEventEnricher
	{
		public TEvent Enrich<TEvent>(TEvent @event) where TEvent : class, IDomainEvent => @event;
	}

	private sealed class FakeTrigger : IEventSchedulerTrigger
	{
		public int Signals { get; private set; }

		public void Signal() => Signals++;

		public Task WaitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private sealed class FakePublisher : IEventPublisher
	{
		public Action<IEvent>? OnPublish { get; set; }

		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent
		{
			OnPublish?.Invoke(@event);
			return Task.CompletedTask;
		}
	}

	private sealed class FakeOutbox : IOutboxStore
	{
		public List<IIntegrationEvent> Enqueued { get; } = [];

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default)
		{
			var list = events.ToList();
			ArgumentOutOfRangeException.ThrowIfEqual(list.Count, 0);
			Enqueued.AddRange(list);
			return Task.CompletedTask;
		}

		public Task<IReadOnlyList<IIntegrationEvent>> DequeueAsync(int maxEvents = 10, TimeSpan? visibilityTimeout = null, int? maxAttempts = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Task FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();
	}

	private sealed class FakeEventStore : IEventStore
	{
		public int FailuresBeforeSuccess { get; set; }

		public Action? OnAppend { get; set; }

		public List<IDomainEvent> Appended { get; } = [];

		public Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default)
		{
			OnAppend?.Invoke();
			if (FailuresBeforeSuccess > 0)
			{
				FailuresBeforeSuccess--;
				throw new InvalidOperationException("transient failure");
			}

			IDomainEvent[] events = [.. request.Events.OfType<IDomainEvent>()];
			Appended.AddRange(events);
			return Task.FromResult(AppendResult.Create(
				[.. events.Select(e => e.EventId)],
				request.ExpectedVersion.GetValueOrDefault() + 1,
				request.ExpectedVersion.GetValueOrDefault() + events.Length));
		}

		public IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(ReadStreamRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(ReadAllStreamsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task DeleteStreamAsync(DeleteStreamRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task TruncateStreamAsync(TruncateStreamRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncDisposable SubscribeToStream(SubscribeToStreamRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncDisposable SubscribeToAllStreams(SubscribeToAllStreamsRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<EnvelopeResult?> GetLatestSnapshotAsync(Guid ownerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task AppendSnapshotAsync(ISnapshotEvent @event, CancellationToken cancellationToken = default) => throw new NotSupportedException();
	}

	private sealed class FakeUnitOfWork : IDataUnitOfWork
	{
		public int TransactionsBegun { get; private set; }

		public FakeTransaction? LastTransaction { get; private set; }

		public IDataTransaction? CurrentTransaction => LastTransaction is { IsCompleted: false } transaction ? transaction : null;

		public bool HasActiveTransaction => CurrentTransaction is not null;

		public IDataConnectionScope ConnectionScope => throw new NotSupportedException();

		public IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted, CancellationToken cancellationToken = default) =>
			Task.FromResult(BeginTransaction(isolationLevel));

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
		{
			if (HasActiveTransaction)
			{
				throw new InvalidOperationException("A transaction is already active in this scope.");
			}

			TransactionsBegun++;
			LastTransaction = new FakeTransaction();
			return LastTransaction;
		}

		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class FakeTransaction : IDataTransaction
	{
		public DbTransaction DbTransaction => throw new NotSupportedException();
		public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
		public bool IsCompleted => IsCommitted || IsRolledBack;
		public bool IsCommitted { get; private set; }
		public bool IsRolledBack { get; private set; }

		public Task CommitAsync(CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			IsCommitted = true;
			return Task.CompletedTask;
		}

		public void Commit() => IsCommitted = true;

		public Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			IsRolledBack = true;
			return Task.CompletedTask;
		}

		public void Rollback() => IsRolledBack = true;

		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}
}
