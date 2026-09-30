using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;

using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>AggregateStore's transaction: an uncancellable rollback, and no scheduler signal inside an outer transaction.</summary>
public sealed class AggregateStoreTransactionTests
{
	[Fact]
	public async Task AppendAsync_WhenCancelled_RollsBackWithoutTheCallerToken()
	{
		var unitOfWork = new FakeUnitOfWork(active: false);
		AggregateStore<ProbeCounter> store = Create(unitOfWork, new CountingTrigger(), new ListOutbox());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());
		using var cancellation = new CancellationTokenSource();
		await cancellation.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AppendAsync(counter, cancellation.Token));

		Assert.True(unitOfWork.Last!.IsRolledBack);
		Assert.False(unitOfWork.Last.RollbackToken.CanBeCanceled);
	}

	[Fact]
	public async Task AppendAsync_InsideAnActiveTransaction_StillSignals()
	{
		var trigger = new CountingTrigger();
		var outbox = new ListOutbox();
		AggregateStore<ProbeCounter> store = Create(new FakeUnitOfWork(active: true), trigger, outbox);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);

		// Until Xpandables.Data offers a post-commit hook: with locking reads the woken scheduler waits for the outer
		// commit and delivers at once; otherwise the next poll does.
		Assert.Equal(1, trigger.Signals);
		Assert.Single(outbox.Enqueued);
	}

	[Fact]
	public async Task AppendAsync_OutsideATransaction_Signals()
	{
		var trigger = new CountingTrigger();
		AggregateStore<ProbeCounter> store = Create(new FakeUnitOfWork(active: false), trigger, new ListOutbox());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);

		Assert.Equal(1, trigger.Signals);
	}

	private static AggregateStore<ProbeCounter> Create(FakeUnitOfWork unitOfWork, CountingTrigger trigger, ListOutbox outbox) =>
		new(
			new FakeEventStore(),
			new IdentityEnricher(),
			Options.Create(new SnapshotOptions()),
			outbox,
			new NoPublisher(),
			unitOfWork,
			new PendingIntegrationEvents(),
			trigger);

	private sealed class RecordingTransaction : IDataTransaction
	{
		public CancellationToken RollbackToken { get; private set; }

		public DbTransaction DbTransaction => throw new NotSupportedException();

		public IsolationLevel IsolationLevel => IsolationLevel.Unspecified;

		public bool IsCompleted => IsCommitted || IsRolledBack;

		public bool IsCommitted { get; private set; }

		public bool IsRolledBack { get; private set; }

		public Task CommitAsync(CancellationToken cancellationToken = default)
		{
			IsCommitted = true;
			return Task.CompletedTask;
		}

		public void Commit() => IsCommitted = true;

		public Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			// Like ADO.NET: a cancelled token fails the rollback itself.
			RollbackToken = cancellationToken;
			cancellationToken.ThrowIfCancellationRequested();
			IsRolledBack = true;
			return Task.CompletedTask;
		}

		public void Rollback() => IsRolledBack = true;

		public void Dispose()
		{
		}

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class FakeUnitOfWork(bool active) : IDataUnitOfWork
	{
		public RecordingTransaction? Last { get; private set; }

		public IDataConnectionScope ConnectionScope => throw new NotSupportedException();

		public IDataTransaction? CurrentTransaction => Last;

		public bool HasActiveTransaction => active;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default)
		{
			Last = new RecordingTransaction();
			return Task.FromResult<IDataTransaction>(Last);
		}

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => throw new NotSupportedException();

		public void Dispose()
		{
		}

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class FakeEventStore : IEventStore
	{
		public Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			IDomainEvent[] events = [.. request.Events.OfType<IDomainEvent>()];
			long first = request.ExpectedVersion.GetValueOrDefault() + 1;
			return Task.FromResult(AppendResult.Create([.. events.Select(@event => @event.EventId)], first, first + events.Length - 1));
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

	private sealed class ListOutbox : IOutboxStore
	{
		public List<IIntegrationEvent> Enqueued { get; } = [];

		public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default)
		{
			Enqueued.AddRange(events);
			return Task.CompletedTask;
		}

		public Task<OutboxClaim> ClaimAsync(int maxEvents, TimeSpan lease, int? maxAttempts = null, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task CompleteAsync(IEnumerable<CompletedOutboxEvent> successes, CancellationToken cancellationToken = default) => throw new NotSupportedException();

		public Task<IReadOnlyCollection<Guid>> FailAsync(IEnumerable<FailedOutboxEvent> failures, CancellationToken cancellationToken = default) => throw new NotSupportedException();
	}

	private sealed class CountingTrigger : IEventSchedulerTrigger
	{
		public int Signals { get; private set; }

		public void Signal() => Signals++;

		public Task WaitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private sealed class NoPublisher : IEventPublisher
	{
		public Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
			where TEvent : class, IEvent => Task.CompletedTask;
	}

	private sealed class IdentityEnricher : IDomainEventEnricher
	{
		public TDomainEvent Enrich<TDomainEvent>(TDomainEvent @event)
			where TDomainEvent : class, IDomainEvent => @event;
	}
}
