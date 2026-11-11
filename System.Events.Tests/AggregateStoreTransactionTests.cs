using System.Data;
using System.Data.Common;
using System.Events.Domain;
using System.Events.DomainEvents;
using System.Events.IntegrationEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Events.Tests;

/// <summary>AggregateStore's transaction: an uncancellable rollback, and the scheduler signal after the outermost commit.</summary>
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
	public async Task AppendAsync_CommitAndRollbackFail_ThrowsTheCommitFailure()
	{
		var commitFailure = new InvalidOperationException("commit failed");
		var unitOfWork = new FakeUnitOfWork(active: false)
		{
			CommitFailure = commitFailure,
			RollbackFailure = new InvalidOperationException("rollback failed"),
		};
		var logger = new ListLogger<AggregateStore<ProbeCounter>>();
		AggregateStore<ProbeCounter> store = Create(unitOfWork, new CountingTrigger(), new ListOutbox(), logger);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendAsync(counter));

		Assert.Same(commitFailure, thrown);
		Assert.NotEmpty(counter.GetUncommittedEvents());
		Assert.Single(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Error);
	}

	[Fact]
	public async Task AppendAsync_BeginTransactionFails_PutsTheCarriedIntegrationEventsBack()
	{
		var beginFailure = new InvalidOperationException("begin failed");
		var pending = new PendingIntegrationEvents();
		var carried = new InboxProbeEvent();
		pending.Add(carried);
		AggregateStore<ProbeCounter> store = Create(
			new FakeUnitOfWork(active: false) { BeginFailure = beginFailure }, new CountingTrigger(), new ListOutbox(), pending: pending);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendAsync(counter));

		Assert.Same(beginFailure, thrown);
		Assert.Same(carried, Assert.Single(pending.Snapshot()));
	}

	[Fact]
	public async Task AppendAsync_EnricherFails_PutsTheCarriedIntegrationEventsBack()
	{
		var pending = new PendingIntegrationEvents();
		var carried = new InboxProbeEvent();
		pending.Add(carried);
		var unitOfWork = new FakeUnitOfWork(active: false);
		AggregateStore<ProbeCounter> store = Create(unitOfWork, new CountingTrigger(), new ListOutbox(), pending: pending, enricher: new FailingEnricher());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await Assert.ThrowsAsync<InvalidOperationException>(() => store.AppendAsync(counter));

		Assert.Same(carried, Assert.Single(pending.Snapshot()));
		Assert.Null(unitOfWork.Last);
	}

	[Fact]
	public async Task AppendAsync_InsideAnActiveTransaction_SignalsOnlyAfterTheOuterCommit()
	{
		var trigger = new CountingTrigger();
		var outbox = new ListOutbox();
		var unitOfWork = new FakeUnitOfWork(active: true);
		AggregateStore<ProbeCounter> store = Create(unitOfWork, trigger, outbox);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);

		// The rows become visible when the outer transaction commits: the scheduler is woken then, not before.
		Assert.Equal(0, trigger.Signals);
		Assert.Single(outbox.Enqueued);
		Assert.Empty(counter.GetUncommittedEvents());

		unitOfWork.Last!.CommitOuter();
		Assert.Equal(1, trigger.Signals);
	}

	[Fact]
	public async Task AppendAsync_InsideAnActiveTransaction_OuterRollback_DoesNotSignal()
	{
		var trigger = new CountingTrigger();
		var unitOfWork = new FakeUnitOfWork(active: true);
		AggregateStore<ProbeCounter> store = Create(unitOfWork, trigger, new ListOutbox());
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter, [new InboxProbeEvent()]);
		unitOfWork.Last!.RollbackOuter();

		Assert.Equal(0, trigger.Signals);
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

	[Fact] // a deadlock victim, or any error under XACT_ABORT: the server ends the transaction, and the savepoint with it
	public async Task AppendAsync_SnapshotAndItsSavepointRollbackFail_ThrowsTheSnapshotFailure_SoARetrySeesIt()
	{
		var snapshotFailure = new FakeDbException();
		var unitOfWork = new FakeUnitOfWork(active: false) { Scope = new SavepointScope() };
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		var store = new AggregateStore<SnapshotCounter>(
			new FakeEventStore { SnapshotFailure = snapshotFailure },
			new IdentityEnricher(),
			Options.Create(new SnapshotOptions { SnapshotFrequency = 1 }),
			new ListOutbox(),
			new NoPublisher(),
			unitOfWork,
			new PendingIntegrationEvents(),
			new CountingTrigger(),
			logger: logger);
		var counter = new SnapshotCounter();
		counter.Increment(Guid.CreateVersion7());

		FakeDbException thrown = await Assert.ThrowsAsync<FakeDbException>(() => store.AppendAsync(counter));

		Assert.Same(snapshotFailure, thrown);
		Assert.True(unitOfWork.Last!.IsRolledBack);
		Assert.Contains(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Error);
	}

	[Fact] // SqlClient reports a cancelled command as a SqlException: the cancellation, not the exception's type, decides
	public async Task AppendAsync_SnapshotFailsOnceCancelled_FailsTheAppend_WithoutASnapshotWarning()
	{
		using var cancellation = new CancellationTokenSource();
		var snapshotFailure = new FakeDbException();
		var unitOfWork = new FakeUnitOfWork(active: false) { Scope = new SavepointScope { RollbackFails = false } };
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		AggregateStore<SnapshotCounter> store = SnapshotStore(
			new FakeEventStore { SnapshotFailure = snapshotFailure, OnSnapshot = cancellation.Cancel }, unitOfWork, logger);
		var counter = new SnapshotCounter();
		counter.Increment(Guid.CreateVersion7());

		FakeDbException thrown = await Assert.ThrowsAsync<FakeDbException>(() => store.AppendAsync(counter, cancellation.Token));

		Assert.Same(snapshotFailure, thrown);
		Assert.True(unitOfWork.Last!.IsRolledBack);
		Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning);
	}

	[Fact] // an ambient transaction takes no savepoint: a failure before the database is logged, the append commits
	public async Task AppendAsync_InAnAmbientTransaction_MementoFailure_IsLogged_AndTheAppendCommits()
	{
		var unitOfWork = new FakeUnitOfWork(active: false) { Ambient = true };
		var logger = new ListLogger<AggregateStore<SnapshotCounter>>();
		AggregateStore<SnapshotCounter> store = SnapshotStore(
			new FakeEventStore { SnapshotFailure = new InvalidOperationException("the memento cannot be written") }, unitOfWork, logger);
		var counter = new SnapshotCounter();
		counter.Increment(Guid.CreateVersion7());

		await store.AppendAsync(counter);

		Assert.True(unitOfWork.Last!.IsCommitted);
		Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning
			&& entry.Message.Contains("failed; the append goes on without it", StringComparison.Ordinal));
	}

	[Fact] // ... and a database failure, which may have aborted the transaction, fails the append
	public async Task AppendAsync_InAnAmbientTransaction_DatabaseFailure_FailsTheAppend()
	{
		var snapshotFailure = new FakeDbException();
		var unitOfWork = new FakeUnitOfWork(active: false) { Ambient = true };
		AggregateStore<SnapshotCounter> store = SnapshotStore(
			new FakeEventStore { SnapshotFailure = snapshotFailure }, unitOfWork, new ListLogger<AggregateStore<SnapshotCounter>>());
		var counter = new SnapshotCounter();
		counter.Increment(Guid.CreateVersion7());

		Assert.Same(snapshotFailure, await Assert.ThrowsAsync<FakeDbException>(() => store.AppendAsync(counter)));
		Assert.True(unitOfWork.Last!.IsRolledBack);
	}

	[Fact] // the server already ended the transaction (a deadlock victim, XACT_ABORT): its rollback failure is no error
	public async Task AppendAsync_CommitFails_InATransactionTheDatabaseEnded_LogsNoRollbackError()
	{
		var commitFailure = new FakeDbException();
		var unitOfWork = new FakeUnitOfWork(active: false)
		{
			CommitFailure = commitFailure,
			RollbackFailure = new InvalidOperationException("This SqlTransaction has completed; it is no longer usable."),
			Ended = true,
		};
		var logger = new ListLogger<AggregateStore<ProbeCounter>>();
		AggregateStore<ProbeCounter> store = Create(unitOfWork, new CountingTrigger(), new ListOutbox(), logger);
		var counter = new ProbeCounter();
		counter.Increment(Guid.CreateVersion7());

		Assert.Same(commitFailure, await Assert.ThrowsAsync<FakeDbException>(() => store.AppendAsync(counter)));
		Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Error);
	}

	private static AggregateStore<SnapshotCounter> SnapshotStore(FakeEventStore events, FakeUnitOfWork unitOfWork, ListLogger<AggregateStore<SnapshotCounter>> logger) =>
		new(
			events,
			new IdentityEnricher(),
			Options.Create(new SnapshotOptions { SnapshotFrequency = 1 }),
			new ListOutbox(),
			new NoPublisher(),
			unitOfWork,
			new PendingIntegrationEvents(),
			new CountingTrigger(),
			logger: logger);

	private sealed class FakeDbException() : DbException("chosen as the deadlock victim");

	// A provider transaction: the database ended it when it has no connection any more (ADO.NET's zombied transaction).
	private sealed class FakeDbTransaction(bool ended) : DbTransaction
	{
		private static readonly Microsoft.Data.Sqlite.SqliteConnection Live = new();

		public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;

		protected override DbConnection? DbConnection => ended ? null : Live;

		public override void Commit()
		{
		}

		public override void Rollback()
		{
		}
	}

	// By default its savepoints cannot be rolled back: the server already ended the transaction.
	private sealed class SavepointScope : IDataConnectionScope
	{
		public bool RollbackFails { get; init; } = true;

		public DbConnection Connection => throw new NotSupportedException();

		public SqlDialect Dialect => throw new NotSupportedException();

		public SqlDialectDefinition Definition => throw new NotSupportedException();

		public IDataTransaction? CurrentTransaction => throw new NotSupportedException();

		public bool HasActiveTransaction => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default) =>
			throw new NotSupportedException();

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified) => throw new NotSupportedException();

		public Task<IDataTransaction> BeginSavepointAsync(string? name = null, CancellationToken cancellationToken = default) =>
			Task.FromResult<IDataTransaction>(new RecordingTransaction(joined: false)
			{
				RollbackFailure = RollbackFails ? new InvalidOperationException("This SqlTransaction has completed; it is no longer usable.") : null,
			});

		public DbCommand CreateCommand() => throw new NotSupportedException();

		public DbCommand CreateCommand(SqlQueryResult queryResult) => throw new NotSupportedException();

		public void Dispose()
		{
		}

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private static AggregateStore<ProbeCounter> Create(
		FakeUnitOfWork unitOfWork,
		CountingTrigger trigger,
		ListOutbox outbox,
		Microsoft.Extensions.Logging.ILogger<AggregateStore<ProbeCounter>>? logger = null,
		IPendingIntegrationEvents? pending = null,
		IDomainEventEnricher? enricher = null) =>
		new(
			new FakeEventStore(),
			enricher ?? new IdentityEnricher(),
			Options.Create(new SnapshotOptions()),
			outbox,
			new NoPublisher(),
			unitOfWork,
			pending ?? new PendingIntegrationEvents(),
			trigger,
			logger: logger);

	// Joined, it behaves as a participant: its callbacks wait for the outer transaction's outcome.
	private sealed class RecordingTransaction(bool joined) : IDataTransaction
	{
		private readonly List<Action> _callbacks = [];

		public Exception? CommitFailure { get; init; }

		public Exception? RollbackFailure { get; init; }

		public bool Ended { get; init; }

		public CancellationToken RollbackToken { get; private set; }

		public void OnCommitted(Action callback)
		{
			if (IsCommitted && !joined)
			{
				callback();
				return;
			}

			_callbacks.Add(callback);
		}

		public void OnCommitted(Func<CancellationToken, ValueTask> callback) => OnCommitted(() => callback(CancellationToken.None).AsTask().GetAwaiter().GetResult());

		public void CommitOuter() => _callbacks.ForEach(callback => callback());

		public void RollbackOuter() => _callbacks.Clear();

		public DbTransaction DbTransaction => new FakeDbTransaction(Ended);

		public IsolationLevel IsolationLevel => IsolationLevel.Unspecified;

		public bool IsCompleted => IsCommitted || IsRolledBack;

		public bool IsCommitted { get; private set; }

		public bool IsRolledBack { get; private set; }

		public Task CommitAsync(CancellationToken cancellationToken = default)
		{
			if (CommitFailure is not null)
			{
				throw CommitFailure;
			}

			IsCommitted = true;
			return Task.CompletedTask;
		}

		public void Commit() => IsCommitted = true;

		public Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			// Like ADO.NET: a cancelled token fails the rollback itself.
			RollbackToken = cancellationToken;
			cancellationToken.ThrowIfCancellationRequested();
			if (RollbackFailure is not null)
			{
				throw RollbackFailure;
			}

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

		public Exception? CommitFailure { get; init; }

		public Exception? RollbackFailure { get; init; }

		public Exception? BeginFailure { get; init; }

		// The database ended the transactions it begins.
		public bool Ended { get; init; }

		// An ambient System.Transactions transaction: no local transaction, so no savepoint.
		public bool Ambient { get; init; }

		public IDataConnectionScope? Scope { get; init; }

		public IDataConnectionScope ConnectionScope => Scope ?? throw new NotSupportedException();

		public IDataTransaction? CurrentTransaction => Ambient ? null : Last;

		public bool HasActiveTransaction => active;

		public IDataRepository<TEntity> GetRepository<TEntity>()
			where TEntity : class => throw new NotSupportedException();

		public Task<IDataTransaction> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default)
		{
			if (BeginFailure is not null)
			{
				throw BeginFailure;
			}

			Last = new RecordingTransaction(joined: active) { CommitFailure = CommitFailure, RollbackFailure = RollbackFailure, Ended = Ended };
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

		public Exception? SnapshotFailure { get; init; }

		// Runs as the snapshot is written, before it fails.
		public Action? OnSnapshot { get; init; }

		public Task AppendSnapshotAsync(ISnapshotEvent @event, CancellationToken cancellationToken = default)
		{
			OnSnapshot?.Invoke();
			throw SnapshotFailure ?? new NotSupportedException();
		}

		public Task PruneSnapshotsAsync(Guid ownerId, int keep, CancellationToken cancellationToken = default) => Task.CompletedTask;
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
		public Task<long> CountPendingAsync(int maxAttempts, CancellationToken cancellationToken = default) => Task.FromResult(0L);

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

	private sealed class FailingEnricher : IDomainEventEnricher
	{
		public TDomainEvent Enrich<TDomainEvent>(TDomainEvent @event)
			where TDomainEvent : class, IDomainEvent => throw new InvalidOperationException("enrich failed");
	}
}
