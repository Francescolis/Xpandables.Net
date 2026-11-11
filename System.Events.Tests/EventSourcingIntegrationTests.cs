using System.Collections.Concurrent;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

namespace System.Events.Tests;

public sealed class EventSourcingIntegrationTests
{
    [Fact]
    public async Task ShouldCreateAggregate_StoreEvents_AndReconstructFromStream()
    {
        var eventStore = new InMemoryEventStore();
        var accountId = Guid.CreateVersion7();

		BankAccount aggregate = BankAccount.Factory.Create(CreateArgs.Empty);
        aggregate.OpenAccount(accountId, "Alice", 1000m);
        aggregate.Deposit(500m);
        aggregate.Withdraw(200m);

		IReadOnlyCollection<IDomainEvent> uncommitted = aggregate.DequeueUncommittedEvents();
        Assert.Equal(3, uncommitted.Count);

        var appendRequest = new AppendRequest
        {
            StreamId = accountId,
            Events = uncommitted,
            ExpectedVersion = -1
        };
		AppendResult result = await eventStore.AppendToStreamAsync(appendRequest);
        Assert.NotEmpty(result.EventIds);
        aggregate.MarkEventsAsCommitted();

		BankAccount loaded = BankAccount.Factory.Create(CreateArgs.Empty);
        var readRequest = new ReadStreamRequest
        {
            StreamId = accountId,
            FromVersion = -1,
            MaxCount = int.MaxValue
        };
        var envelopeResults = new List<EnvelopeResult>();
        await foreach (EnvelopeResult envelope in eventStore.ReadStreamAsync(readRequest))
        {
            envelopeResults.Add(envelope);
        }

        var storedEvents = envelopeResults
            .Select(e => e.Event)
            .OfType<IDomainEvent>()
            .ToList();

        loaded.Replay(storedEvents);

        Assert.Equal(accountId, loaded.StreamId);
        Assert.Equal(1300m, loaded.Balance);
        Assert.Equal("Alice", loaded.AccountHolder);
        Assert.Equal(BankAccountState.Active, loaded.State);
        Assert.Equal(3, storedEvents.Count);
    }

    [Fact]
    public async Task ShouldReconstructAggregateState_FromEventHistory()
    {
        var eventStore = new InMemoryEventStore();
        var accountId = Guid.CreateVersion7();

		BankAccount aggregate = BankAccount.Factory.Create(CreateArgs.Empty);
        aggregate.OpenAccount(accountId, "Bob", 500m);
        aggregate.Deposit(100m);
        aggregate.Freeze();

		IReadOnlyCollection<IDomainEvent> events = aggregate.DequeueUncommittedEvents();
        await eventStore.AppendToStreamAsync(new AppendRequest
        {
            StreamId = accountId,
            Events = events,
            ExpectedVersion = -1
        });

		BankAccount loaded = BankAccount.Factory.Create(CreateArgs.Empty);
        var storedEvents = new List<IDomainEvent>();
        await foreach (EnvelopeResult envelope in eventStore.ReadStreamAsync(new ReadStreamRequest
        {
            StreamId = accountId,
            FromVersion = -1,
            MaxCount = int.MaxValue
        }))
        {
            if (envelope.Event is IDomainEvent domainEvent)
            {
                storedEvents.Add(domainEvent);
            }
        }
        loaded.Replay(storedEvents);

        Assert.Equal(600m, loaded.Balance);
        Assert.Equal(BankAccountState.Frozen, loaded.State);
        Assert.Equal(3, storedEvents.Count);
    }

    [Fact]
    public async Task ShouldHandleConcurrentAppends_WithOptimisticConcurrency()
    {
        var eventStore = new InMemoryEventStore();
        var accountId = Guid.CreateVersion7();

		BankAccount aggregate = BankAccount.Factory.Create(CreateArgs.Empty);
        aggregate.OpenAccount(accountId, "Concurrent", 1000m);
		IReadOnlyCollection<IDomainEvent> events = aggregate.DequeueUncommittedEvents();

        await eventStore.AppendToStreamAsync(new AppendRequest
        {
            StreamId = accountId,
            Events = events,
            ExpectedVersion = -1
        });

		AppendResult appendResult = await eventStore.AppendToStreamAsync(new AppendRequest
        {
            StreamId = accountId,
            Events = [new MoneyDeposited { StreamId = accountId, Amount = 100m }],
            ExpectedVersion = 0
        });

        Assert.NotEmpty(appendResult.EventIds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            eventStore.AppendToStreamAsync(new AppendRequest
            {
                StreamId = accountId,
                Events = [new MoneyDeposited { StreamId = accountId, Amount = 50m }],
                ExpectedVersion = 0
            }));
    }

    [Fact]
    public async Task ShouldEnqueueAndDequeueOutboxMessages()
    {
        var outbox = new InMemoryOutboxStore();
        var events = new IIntegrationEvent[]
        {
            new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 1000m),
            new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 500m)
        };

        await outbox.EnqueueAsync(events);

		IReadOnlyList<IntegrationEventEnvelope> dequeued = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;
        Assert.Equal(2, dequeued.Count);

        await outbox.CompleteAsync(dequeued.Select(e => new CompletedOutboxEvent(e.EventId)));

		IReadOnlyList<IntegrationEventEnvelope> empty = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;
        Assert.Empty(empty);
    }

    [Fact]
    public async Task ShouldFailOutboxMessages()
    {
        var outbox = new InMemoryOutboxStore();
        var evt = new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 100m);

        await outbox.EnqueueAsync([evt]);
		IReadOnlyList<IntegrationEventEnvelope> dequeued = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;
        Assert.Single(dequeued);

        await outbox.FailAsync([new FailedOutboxEvent(evt.EventId, "Processing failed")]);

		IReadOnlyList<IntegrationEventEnvelope> empty = (await outbox.ClaimAsync(10, TimeSpan.FromMinutes(5))).Events;
        Assert.Empty(empty);
    }

    [Fact]
    public async Task ShouldHandleInboxReceiveAndComplete()
    {
        var inbox = new InMemoryInboxStore();
        var evt = new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 100m);

		InboxReceiveResult result = await inbox.ReceiveAsync(evt, "test-consumer");
        Assert.Equal(EventStatus.ACCEPTED, result.Status);

        await inbox.CompleteAsync(CancellationToken.None,
            new CompletedInboxEvent(evt.EventId, "test-consumer"));

		InboxReceiveResult duplicate = await inbox.ReceiveAsync(evt, "test-consumer");
        Assert.Equal(EventStatus.DUPLICATE, duplicate.Status);
    }

    [Fact]
    public async Task ShouldHandleInboxFailures()
    {
        var inbox = new InMemoryInboxStore();
        var evt = new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 100m);

        await inbox.ReceiveAsync(evt, "consumer1");
        await inbox.FailAsync(CancellationToken.None,
            new FailedInboxEvent(evt.EventId, "consumer1", "Error occurred"));
    }

    [Fact]
    public async Task ShouldDetectDuplicateInboxEvents()
    {
        var inbox = new InMemoryInboxStore();
        var evt = new AccountCreatedIntegrationEvent(Guid.CreateVersion7(), 100m);

		InboxReceiveResult first = await inbox.ReceiveAsync(evt, "consumer");
        Assert.Equal(EventStatus.ACCEPTED, first.Status);

		InboxReceiveResult second = await inbox.ReceiveAsync(evt, "consumer");
        Assert.Equal(EventStatus.DUPLICATE, second.Status);
    }

    [Fact]
    public async Task ShouldStreamExistsReturnCorrectValue()
    {
        var eventStore = new InMemoryEventStore();
        var accountId = Guid.CreateVersion7();

        Assert.False(await eventStore.StreamExistsAsync(accountId));

		BankAccount aggregate = BankAccount.Factory.Create(CreateArgs.Empty);
        aggregate.OpenAccount(accountId, "Stream", 100m);
		IReadOnlyCollection<IDomainEvent> events = aggregate.DequeueUncommittedEvents();
        await eventStore.AppendToStreamAsync(new AppendRequest
        {
            StreamId = accountId,
            Events = events,
            ExpectedVersion = -1
        });

        Assert.True(await eventStore.StreamExistsAsync(accountId));
    }

    [Fact]
    public async Task ShouldReturnCorrectStreamVersion()
    {
        var eventStore = new InMemoryEventStore();
        var accountId = Guid.CreateVersion7();

        Assert.Equal(-1, await eventStore.GetStreamVersionAsync(accountId));

		BankAccount aggregate = BankAccount.Factory.Create(CreateArgs.Empty);
        aggregate.OpenAccount(accountId, "Version", 100m);
        aggregate.Deposit(50m);
		IReadOnlyCollection<IDomainEvent> events = aggregate.DequeueUncommittedEvents();
        await eventStore.AppendToStreamAsync(new AppendRequest
        {
            StreamId = accountId,
            Events = events,
            ExpectedVersion = -1
        });

        Assert.Equal(1, await eventStore.GetStreamVersionAsync(accountId));
    }

    // ──────────────────────────────────────────────
    // Domain events
    // ──────────────────────────────────────────────

    private sealed record AccountOpened : DomainEvent
    {
        public required string AccountHolder { get; init; }
        public required decimal InitialBalance { get; init; }
    }

    private sealed record MoneyDeposited : DomainEvent
    {
        public required decimal Amount { get; init; }
    }

    private sealed record MoneyWithdrawn : DomainEvent
    {
        public required decimal Amount { get; init; }
    }

    private sealed record AccountFrozen : DomainEvent;

    private sealed record AccountClosed : DomainEvent;

    // ──────────────────────────────────────────────
    // Aggregates
    // ──────────────────────────────────────────────

    private enum BankAccountState { Active, Frozen, Closed }

    private sealed class BankAccount : Aggregate, IAggregateFactory<BankAccount>
    {
        public decimal Balance { get; private set; }
        public string AccountHolder { get; private set; } = string.Empty;
        public BankAccountState State { get; private set; } = BankAccountState.Active;

        public BankAccount()
        {
            On<AccountOpened>(Handle);
            On<MoneyDeposited>(Handle);
            On<MoneyWithdrawn>(Handle);
            On<AccountFrozen>(Handle);
            On<AccountClosed>(Handle);
        }

        public static BankAccount Create(CreateArgs args) => new();

        public void OpenAccount(Guid accountId, string holder, decimal initialDeposit)
        {
            if (initialDeposit < 0)
                throw new InvalidOperationException("Initial deposit must be non-negative.");

            AppendEvent(new AccountOpened
            {
                StreamId = accountId,
                AccountHolder = holder,
                InitialBalance = initialDeposit
            });
        }

        public void Deposit(decimal amount)
        {
            if (amount <= 0)
                throw new InvalidOperationException("Deposit amount must be positive.");
            if (State != BankAccountState.Active)
                throw new InvalidOperationException("Account is not active.");

            AppendEvent(new MoneyDeposited { StreamId = Guid.Empty, Amount = amount });
        }

        public void Withdraw(decimal amount)
        {
            if (amount <= 0)
                throw new InvalidOperationException("Withdrawal amount must be positive.");
            if (State != BankAccountState.Active)
                throw new InvalidOperationException("Account is not active.");
            if (amount > Balance)
                throw new InvalidOperationException("Insufficient funds.");

            AppendEvent(new MoneyWithdrawn { StreamId = Guid.Empty, Amount = amount });
        }

        public void Freeze()
        {
            if (State != BankAccountState.Active)
                throw new InvalidOperationException("Only active accounts can be frozen.");

            AppendEvent(new AccountFrozen { StreamId = Guid.Empty });
        }

        public void Close()
        {
            if (State == BankAccountState.Closed)
                throw new InvalidOperationException("Account is already closed.");

            AppendEvent(new AccountClosed { StreamId = Guid.Empty });
        }

        private void Handle(AccountOpened @event)
        {
            AccountHolder = @event.AccountHolder;
            Balance = @event.InitialBalance;
            State = BankAccountState.Active;
        }

        private void Handle(MoneyDeposited @event) => Balance += @event.Amount;

        private void Handle(MoneyWithdrawn @event) => Balance -= @event.Amount;

        private void Handle(AccountFrozen @event) => State = BankAccountState.Frozen;

        private void Handle(AccountClosed @event) => State = BankAccountState.Closed;

        public static class Factory
        {
            public static BankAccount Create(CreateArgs args) => BankAccount.Create(args);
        }
    }

    // ──────────────────────────────────────────────
    // Integration event
    // ──────────────────────────────────────────────

    private sealed record AccountCreatedIntegrationEvent : IntegrationEvent
    {
        public AccountCreatedIntegrationEvent(Guid accountId, decimal initialBalance)
        {
            EventId = Guid.CreateVersion7();
            OccurredOn = DateTime.UtcNow;
        }
    }

    private sealed record MoneyDepositedIntegrationEvent : IntegrationEvent;

    // ──────────────────────────────────────────────
    // In-Memory IEventStore
    // ──────────────────────────────────────────────

    private sealed class InMemoryEventStore : IEventStore
    {
        private readonly ConcurrentDictionary<Guid, List<StoredEvent>> _streams = new();
        private long _globalSequence;

        private sealed record StoredEvent(
            long GlobalPosition,
            IEvent Event,
            Guid StreamId,
            string StreamName,
            long StreamVersion,
            DateTime OccurredOn);

        public Task<AppendResult> AppendToStreamAsync(AppendRequest request, CancellationToken cancellationToken = default)
        {
			List<StoredEvent> stream = _streams.GetOrAdd(request.StreamId, _ => []);
            var eventList = request.Events.ToList();

            long currentVersion = stream.Count > 0 ? stream[^1].StreamVersion : -1;

            if (request.ExpectedVersion.HasValue && currentVersion != request.ExpectedVersion.Value)
            {
                throw new InvalidOperationException(
                    $"Concurrency violation for aggregate {request.StreamId}. " +
                    $"Expected version {request.ExpectedVersion} but found {currentVersion}.");
            }

            var eventIds = new List<Guid>();
            long nextVersion = currentVersion + 1;

            foreach (IEvent? evt in eventList)
            {
                long seq = Interlocked.Increment(ref _globalSequence);

                var stored = new StoredEvent(
                    seq,
                    evt,
                    request.StreamId,
                    evt is IDomainEvent de ? de.StreamName : string.Empty,
                    nextVersion,
                    evt.OccurredOn);

                stream.Add(stored);
                eventIds.Add(evt.EventId);
                nextVersion++;
            }

            var assignedFirst = currentVersion + 1;
            var assignedLast = currentVersion + eventList.Count;

            return Task.FromResult(AppendResult.Create(
                (IReadOnlyCollection<Guid>)eventIds.AsReadOnly(),
                assignedFirst,
                assignedLast));
        }

        public async IAsyncEnumerable<EnvelopeResult> ReadStreamAsync(
            ReadStreamRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (_streams.TryGetValue(request.StreamId, out List<StoredEvent>? stream))
            {
                var filtered = stream
                    .Where(s => s.StreamVersion > request.FromVersion)
                    .Take(request.MaxCount)
                    .ToList();

                foreach (StoredEvent? stored in filtered)
                {
                    yield return new EnvelopeResult
                    {
                        EventId = stored.Event.EventId,
                        EventName = stored.Event.GetType().Name,
                        OccurredOn = stored.OccurredOn,
                        Event = stored.Event,
                        GlobalPosition = stored.GlobalPosition,
                        StreamId = stored.StreamId,
                        StreamName = stored.StreamName,
                        StreamVersion = stored.StreamVersion,
                        CausationId = stored.Event.CausationId,
                        CorrelationId = stored.Event.CorrelationId
                    };
                }
            }
        }

        public IAsyncEnumerable<EnvelopeResult> ReadAllStreamsAsync(
            ReadAllStreamsRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<long> GetStreamVersionAsync(Guid streamId, CancellationToken cancellationToken = default)
        {
            if (_streams.TryGetValue(streamId, out List<StoredEvent>? stream) && stream.Count > 0)
            {
                return Task.FromResult(stream[^1].StreamVersion);
            }

            return Task.FromResult(-1L);
        }

        public Task<bool> StreamExistsAsync(Guid streamId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_streams.ContainsKey(streamId) && _streams[streamId].Count > 0);

        public Task DeleteStreamAsync(DeleteStreamRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task TruncateStreamAsync(TruncateStreamRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncDisposable SubscribeToStream(
            SubscribeToStreamRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncDisposable SubscribeToAllStreams(
            SubscribeToAllStreamsRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<EnvelopeResult?> GetLatestSnapshotAsync(
            Guid ownerId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<EnvelopeResult?>(null);

        public Task AppendSnapshotAsync(
            ISnapshotEvent @event,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task PruneSnapshotsAsync(Guid ownerId, int keep, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    // ──────────────────────────────────────────────
    // In-Memory IOutboxStore
    // ──────────────────────────────────────────────

    private sealed class InMemoryOutboxStore : IOutboxStore
    {
        private readonly ConcurrentQueue<OutboxEntry> _queue = new();
        private readonly ConcurrentDictionary<Guid, OutboxEntry> _processing = new();
        private readonly ConcurrentDictionary<Guid, OutboxEntry> _completed = new();
        private readonly ConcurrentDictionary<Guid, OutboxEntry> _failed = new();

        private sealed record OutboxEntry(IIntegrationEvent Event, DateTime EnqueuedAt);

        public Task EnqueueAsync(IEnumerable<IIntegrationEvent> events, CancellationToken cancellationToken = default)
        {
            foreach (IIntegrationEvent evt in events)
            {
                _queue.Enqueue(new OutboxEntry(evt, DateTime.UtcNow));
            }

            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid claimId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<long> CountParkedAsync(int maxAttempts, CancellationToken cancellationToken = default) =>
            Task.FromResult(0L);
        public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);

        public Task<OutboxClaim> ClaimAsync(
            int maxEvents,
            TimeSpan lease,
            int? maxAttempts = null,
            CancellationToken cancellationToken = default)
        {
            var result = new List<IntegrationEventEnvelope>();

            for (int i = 0; i < maxEvents; i++)
            {
                if (_queue.TryDequeue(out OutboxEntry? entry))
                {
                    _processing.TryAdd(entry.Event.EventId, entry);
                    result.Add(TestEnvelopes.Of(entry.Event));
                }
                else
                {
                    break;
                }
            }

            return Task.FromResult(new OutboxClaim(Guid.NewGuid(), result.AsReadOnly()));
        }

        public Task CompleteAsync(
            IEnumerable<CompletedOutboxEvent> successes,
            CancellationToken cancellationToken = default)
        {
            foreach (CompletedOutboxEvent success in successes)
            {
                if (_processing.TryRemove(success.EventId, out OutboxEntry? entry))
                {
                    _completed.TryAdd(success.EventId, entry);
                }
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyCollection<Guid>> FailAsync(
            IEnumerable<FailedOutboxEvent> failures,
            CancellationToken cancellationToken = default)
        {
            var matched = new List<Guid>();
            foreach (FailedOutboxEvent failure in failures)
            {
                if (_processing.TryRemove(failure.EventId, out OutboxEntry? entry))
                {
                    _failed.TryAdd(failure.EventId, entry);
                    matched.Add(failure.EventId);
                }
            }

            return Task.FromResult<IReadOnlyCollection<Guid>>(matched);
        }
    }

    // ──────────────────────────────────────────────
    // In-Memory IInboxStore
    // ──────────────────────────────────────────────

    private sealed class InMemoryInboxStore : IInboxStore
    {
        private readonly ConcurrentDictionary<string, InboxEntry> _store = new();

        private sealed record InboxEntry(
            Guid EventId,
            string Consumer,
            EventStatus Status,
            DateTime ReceivedAt);

        public Task<InboxReceiveResult> ReceiveAsync(
            IIntegrationEvent @event,
            string consumer,
            TimeSpan? visibilityTimeout = default,
            CancellationToken cancellationToken = default)
        {
            var key = $"{@event.EventId}:{consumer}";

            if (_store.TryGetValue(key, out InboxEntry? existing))
            {
                return Task.FromResult(new InboxReceiveResult(@event.EventId, EventStatus.DUPLICATE));
            }

            var entry = new InboxEntry(
                @event.EventId,
                consumer,
                EventStatus.ACCEPTED,
                DateTime.UtcNow);

            _store.TryAdd(key, entry);

            return Task.FromResult(new InboxReceiveResult(@event.EventId, EventStatus.ACCEPTED));
        }

        public Task CompleteAsync(
            CancellationToken cancellationToken,
            params CompletedInboxEvent[] events)
        {
            foreach (CompletedInboxEvent evt in events)
            {
                var key = $"{evt.EventId}:{evt.Consumer}";
                if (_store.TryGetValue(key, out InboxEntry? entry))
                {
                    _store[key] = entry with { Status = EventStatus.PROCESSED };
                }
            }

            return Task.CompletedTask;
        }

        public Task FailAsync(
            CancellationToken cancellationToken,
            params FailedInboxEvent[] failures)
        {
            foreach (FailedInboxEvent failure in failures)
            {
                var key = $"{failure.EventId}:{failure.Consumer}";
                if (_store.TryGetValue(key, out InboxEntry? entry))
                {
                    _store[key] = entry with { Status = EventStatus.ONERROR };
                }
            }

            return Task.CompletedTask;
        }

        public Task ReleaseAsync(
            CancellationToken cancellationToken,
            params ReleasedInboxEvent[] events)
        {
            foreach (ReleasedInboxEvent released in events)
            {
                _store.TryRemove($"{released.EventId}:{released.Consumer}", out _);
            }

            return Task.CompletedTask;
        }
    }
}
