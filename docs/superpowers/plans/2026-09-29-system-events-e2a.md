# System.Events review E2a Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the correctness and data defects of Xpandables.Events found by the E2 review (lost events, unreadable snapshots, wrong versions, resurrected deletes, broken publishing setups, colliding inbox consumers, table scripts that do not match the entities).

**Architecture:** `Aggregate` keeps its uncommitted events in a `List` and assigns versions before running handlers; `AggregateStore` has one append core that only marks events committed after the commit and restores drained integration events on rollback; snapshots persist the memento by its own type with the stream version; `EventStore` gets inclusive reads, correct versions and delete semantics; publishing becomes polymorphic, scoped and sequential where it must be; the inbox gets a composite key; the three SQL scripts match the entities, verified against real SQL Server and PostgreSQL in a new container-backed test project.

**Tech Stack:** .NET 10, C# latest, Xpandables.Data 10.1.0 over SQLite (Microsoft.Data.Sqlite 10.0.0) and, in integration tests, SQL Server and PostgreSQL through Testcontainers 4.6.0; xUnit; System.Text.Json source generation.

**Spec:** `docs/superpowers/specs/2026-09-29-system-events-e2a-design.md`

## Global Constraints

- Version stays `10.1.0`; changes are documented in BREAKING-CHANGES `## 10.1.0`, CHANGELOG (`### Xpandables.Events — E2a`) and MIGRATION.
- Other libraries are never edited; their breakages and requests go to `docs/superpowers/pending-adjustments.md`.
- Public members are not deleted for lack of in-repo usage: a member whose behavior cannot be kept is `[Obsolete]`-forwarded.
- System.Events is `IsAotCompatible`: no reflection that the trim analyzers flag (no `Type.GetInterfaces()` on a runtime type, no `MakeGenericType`); libraries build with 0 warnings.
- Files keep UTF-8 BOM + CRLF: after a shell edit run `python $W/crlf.py <file>`; prefer the Write/Edit tools for C# (shell heredocs have failed on quotes before).
- Tests run in the `mcr.microsoft.com/dotnet/sdk:10.0` container; integration tests also mount the Docker socket (Testcontainers).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed.

`$W` is `.superpowers/sdd/2026-09-29-system-events-e2a`. The review findings the spec cites are in `.superpowers/e2-findings/*.md`.

## Review Focus

1. An aggregate saved, failing, then saved again in the same unit of work after a *different* failure point (publisher throws after the outbox enqueue): every event and every integration event is written exactly once on the successful retry (pinned by `Append_PublisherThrows_RetrySavesEventsAndIntegrationEventsOnce`, Task 4).
2. A snapshot of an aggregate whose memento type has no `[CacheType]` attribute: written under the type name, read back when that name resolves; otherwise `InvalidOperationException` naming the missing type — never `{}` (pinned by `Snapshot_WithoutCacheTypeAttribute_UsesTheTypeName`, Task 3).
3. Two concurrent publishes of events of the same runtime type while the polymorphic wrapper cache is being filled: both dispatch to the same wrappers exactly once (pinned by `PolymorphicWrappers_ConcurrentFirstPublish_DispatchOnce`, Task 5).
4. A stream soft-deleted and then appended to again: the new events are readable and the old deleted ones stay hidden, versions continue from the deleted stream's last version (pinned by `SoftDeletedStream_AppendContinuesVersions_OldEventsHidden`, Task 2).
5. An existing database created by a 10.0 script (old column widths, `TIMESTAMP`, inbox PK on `KeyId`): documented `ALTER` statements in MIGRATION; the integration tests create tables only from the new scripts (not executable here — MIGRATION review in Task 8).

---

### Task 0: Workspace and baseline

- [ ] **Step 1:** Create `$W` with `crlf.py` and `green.sh` copied from `.superpowers/sdd/2026-09-29-system-events-e1/` (set `W=.superpowers/sdd/2026-09-29-system-events-e2a`; TESTS/LIBS unchanged: Generators + Events), and `integration.sh` from `.superpowers/sdd/2026-09-28-system-data-d1-correctness/integration.sh` with `W` changed and the project path `System.Events.IntegrationTests/System.Events.IntegrationTests.csproj`.
- [ ] **Step 2:** Run `bash $W/green.sh > $W/baseline.log 2>&1; tail -4 $W/baseline.log`. Expected: 0 warnings; Generators 164/164; Events 163/163. Ledger it.

---

### Task 1: Aggregate — versions before handlers, replay guard, persisted version

**Files:** Modify `System.Events/Domain/Aggregate.cs`. Test: create `System.Events.Tests/AggregateBehaviorTests.cs`.

**Interfaces — Produces:** `internal void RestoreStreamPosition(Guid streamId, long streamVersion)` on `Aggregate` (consumed by Task 4); `ExpectedStreamVersion` = persisted version (consumed by Task 4).

- [ ] **Step 1: Failing tests** (`AggregateBehaviorTests.cs`, namespace `System.Events.Tests`):

```csharp
using System.Events.Domain;
using System.Events.DomainEvents;

namespace System.Events.Tests;

public sealed class AggregateBehaviorTests
{
	[Fact]
	public void EventRaisedFromAHandler_GetsTheNextVersion_InCausalOrder()
	{
		var shop = new Cascade();
		Guid id = Guid.CreateVersion7();

		shop.Start(id);

		long[] versions = [.. shop.GetUncommittedEvents().Select(@event => @event.StreamVersion)];
		string[] kinds = [.. shop.GetUncommittedEvents().Select(@event => @event.GetType().Name)];
		Assert.Equal([0L, 1L], versions);
		Assert.Equal([nameof(CascadeStarted), nameof(CascadeFollowed)], kinds);
		Assert.Equal(1, shop.StreamVersion);
	}

	[Fact]
	public void AppendingWhileReplaying_Throws()
	{
		var shop = new Cascade();
		Guid id = Guid.CreateVersion7();

		Assert.Throws<InvalidOperationException>(() =>
			shop.LoadFromHistory([new CascadeStarted { StreamId = id, StreamVersion = 0 }]));
	}

	[Fact]
	public void ExpectedStreamVersion_IsThePersistedVersion()
	{
		var counter = new ProbeCounter();
		Guid id = Guid.CreateVersion7();
		counter.LoadFromHistory([new ProbeCounted { StreamId = id, StreamVersion = 0 }, new ProbeCounted { StreamId = id, StreamVersion = 1 }]);

		counter.Increment(id);

		Assert.Equal(2, counter.StreamVersion);
		Assert.Equal(1, counter.ExpectedStreamVersion);
		counter.MarkEventsAsCommitted();
		Assert.Equal(2, counter.ExpectedStreamVersion);
	}

	[Fact]
	public void AHandlerThatThrows_LeavesNoUncommittedEvent()
	{
		var failing = new Failing();

		Assert.Throws<InvalidOperationException>(() => failing.Break(Guid.CreateVersion7()));

		Assert.Empty(failing.GetUncommittedEvents());
		Assert.Equal(-1, failing.StreamVersion);
	}
}

public sealed record CascadeStarted : DomainEvent;

public sealed record CascadeFollowed : DomainEvent;

/// <summary>Raises a second event from the handler of the first, as AggregateStateContext hooks do.</summary>
public sealed class Cascade : Aggregate, IAggregateFactory<Cascade>
{
	public Cascade()
	{
		On<CascadeStarted>(@event => AppendEvent(new CascadeFollowed { StreamId = @event.StreamId }));
		On<CascadeFollowed>(_ => { });
	}

	public static Cascade Create(CreateArgs args) => new();

	public void Start(Guid id) => AppendEvent(new CascadeStarted { StreamId = id });
}

public sealed record FailingEvent : DomainEvent;

public sealed class Failing : Aggregate, IAggregateFactory<Failing>
{
	public Failing() => On<FailingEvent>(_ => throw new InvalidOperationException("handler failed"));

	public static Failing Create(CreateArgs args) => new();

	public void Break(Guid id) => AppendEvent(new FailingEvent { StreamId = id });
}
```

(`ProbeCounter`/`ProbeCounted` exist in `EventsReflectionFreeTests.cs`.)

- [ ] **Step 2:** Run `TESTS=System.Events.Tests/System.Events.Tests.csproj bash $W/green.sh "FullyQualifiedName~AggregateBehaviorTests"`. Expected: `EventRaisedFromAHandler…` FAILS (versions `[0,0]` or order inverted), `AppendingWhileReplaying_Throws` FAILS (no throw), `ExpectedStreamVersion…` FAILS (2 ≠ 1), `AHandlerThatThrows…` may pass (the handler throws before the enqueue today) — it pins the new order.

- [ ] **Step 3: Implement** in `Aggregate.cs`:
  - `_uncommittedEvents` becomes `private readonly List<IDomainEvent> _uncommittedEvents = [];` (drop `System.Collections.Concurrent`); `GetUncommittedEvents() => [.. _uncommittedEvents];`.
  - fields `private long _persistedVersion = -1;` and `private bool _replaying;`; `public long ExpectedStreamVersion => _persistedVersion;`.
  - `LoadFromHistory(IEnumerable<IDomainEvent>)`: set `_replaying = true` in a `try`/`finally` around the loop; `LoadFromHistory(IDomainEvent)`: `_replaying` guard the same way when called alone (save and restore the previous value), then `Mutate`, `StreamVersion = @event.StreamVersion; _persistedVersion = StreamVersion;`.
  - `MarkEventsAsCommitted()`: `_uncommittedEvents.Clear(); _persistedVersion = StreamVersion;`.
  - `AppendVersioningEvent(IDomainEvent)` and the generic overload: first line after the null check `if (_replaying) throw new InvalidOperationException("Events cannot be appended while the aggregate replays its history.");`; the generic overload calls the non-generic one after building the event (`AppendVersioningEvent((IDomainEvent)domainEvent)` once the factory ran) instead of duplicating the body.
  - `Apply(IDomainEvent @event)`:

```csharp
	private void Apply(IDomainEvent @event)
	{
		// Idempotency for current unit: ignore duplicate event Ids.
		for (int i = 0; i < _uncommittedEvents.Count; i++)
		{
			if (_uncommittedEvents[i].EventId == @event.EventId)
			{
				return;
			}
		}

		if (!_eventHandlers.TryGetValue(@event.GetType(), out Action<IDomainEvent>? handler))
		{
			throw new UnauthorizedAccessException($"The submitted event {@event.GetType().Name} is not authorized.");
		}

		// The version is taken and the event queued before the handler runs, so an event the handler raises gets the
		// next version, after this one. A handler that throws takes back this event and everything it raised.
		long previousVersion = StreamVersion;
		Guid previousId = StreamId;
		int mark = _uncommittedEvents.Count;
		if (StreamId == Guid.Empty && @event.StreamId != Guid.Empty)
		{
			StreamId = @event.StreamId;
		}

		StreamVersion = @event.StreamVersion;
		_uncommittedEvents.Add(@event);
		try
		{
			handler(@event);
		}
		catch
		{
			_uncommittedEvents.RemoveRange(mark, _uncommittedEvents.Count - mark);
			StreamVersion = previousVersion;
			StreamId = previousId;
			throw;
		}
	}
```

  (the dead `@event.StreamVersion <= StreamVersion` branch goes: `AppendVersioningEvent` always sets `StreamVersion + 1`). `Mutate` (used by `LoadFromHistory`) keeps its current body.
  - add `internal void RestoreStreamPosition(Guid streamId, long streamVersion) { StreamId = streamId; StreamVersion = streamVersion; _persistedVersion = streamVersion; }`.

- [ ] **Step 4:** Run `bash $W/green.sh`. Expected: 0 warnings; the four tests pass; Events all pass (163 + 4).
- [ ] **Step 5: Commit** "Assign event versions before handlers run; guard replay; persisted expected version (System.Events E2a)".

---

### Task 2: EventStore — versions, inclusive reads, deletes

**Files:** Modify `System.Events/Data/EventStore.cs`; `System.Events/Domain/AggregateStore.cs` (`ReadFullStreamAsync`: `FromVersion = 0`); `System.Events/DomainEvents/ReadStreamRequest.cs`/`ReadAllStreamsRequest.cs` docs if they disagree. Test: create `System.Events.Tests/EventStoreBehaviorTests.cs`, reusing the SQLite harness of `EventStoresSqliteTests` (move `CreateProvider`, the attach data source and the table creation into an internal `SqliteEventsDatabase : IDisposable` helper in `System.Events.Tests/Support/SqliteEventsDatabase.cs` exposing `ServiceProvider CreateProvider(Action<IServiceCollection>? configure = null)`; `EventStoresSqliteTests` uses it too).

- [ ] **Step 1: Failing tests:**

```csharp
	[Fact] public async Task NullExpectedVersion_OnANewStream_StartsAtZero()
	// append 2 events with ExpectedVersion = null → versions read back [0, 1]; GetStreamVersionAsync == 1
	[Fact] public async Task NullExpectedVersion_OnAnExistingStream_ContinuesFromTheCurrentVersion()
	// append 2 (ExpectedVersion -1), then 1 with null → the third has version 2 (no unique violation)
	[Fact] public async Task AppendResult_ReportsFirstAndLastAssignedVersions()
	// 3 events, ExpectedVersion -1 → FirstAssignedStreamVersion 0, LastAssignedStreamVersion 2
	[Fact] public async Task ReadStream_FromVersion_IsInclusive()
	// 3 events → ReadStream FromVersion 1 returns versions [1, 2]
	[Fact] public async Task ReadAllStreams_FromPosition_IsInclusive_AndMaxCountZeroMeansNoLimit()
	// 3 events → first envelope's GlobalPosition p; ReadAll FromPosition p, MaxCount 0 returns 3
	[Fact] public async Task SoftDelete_HidesTheStream()
	// append, DeleteStreamAsync(HardDelete false) → ReadStream empty, StreamExists false, GetStreamVersion -1
	[Fact] public async Task SoftDeletedStream_AppendContinuesVersions_OldEventsHidden()
	// Review Focus 4: soft-delete a 2-event stream; append with ExpectedVersion null → version assigned 2? — see ruling below
	[Fact] public async Task HardDelete_RemovesTheSnapshots()
	// AppendSnapshotAsync for the stream, hard delete → GetLatestSnapshotAsync returns null
	[Fact] public async Task Append_ANonDomainEvent_Throws()
	// AppendToStreamAsync with an IntegrationEvent in Events → ArgumentException
```

Write each body with the `SqliteEventsDatabase` helper and the `SqliteDeposited` event (`EventStoresSqliteTests.cs`); assertions exactly as the comments state. For `SoftDeletedStream_AppendContinuesVersions_OldEventsHidden`: after a soft delete the stream is *hidden*, so `GetStreamVersion` returns -1, yet the old rows still hold versions 0–1 and the unique `(StreamId, StreamVersion)` index would reject a new version 0. Rule it (spec is silent): version lookups for *appending* (`GetStreamVersionCoreAsync` used by `AppendToStreamAsync`) include deleted rows so numbering continues at 2; reads, `GetStreamVersionAsync` and `StreamExistsAsync` exclude them. The test asserts: append after soft delete with `ExpectedVersion = null` succeeds with version 2, and `ReadStream` returns only that event. Ledger the ruling.

- [ ] **Step 2:** Run the new class; expected failures: null version (versions [1,2]/unique violation), AppendResult (First 2 Last -1), inclusive reads (misses version 1 / position p), MaxCount 0 (empty), soft delete (still readable), hard delete (snapshot still there), non-domain (silently dropped); record each.

- [ ] **Step 3: Implement** in `EventStore.cs`:
  - validate: `if (request.Events.Any(e => e is not IDomainEvent)) throw new ArgumentException("Only domain events can be appended to a stream.", nameof(request));` before building the batch.
  - `long current = await GetStreamVersionCoreAsync(request.StreamId, includeDeleted: true, cancellationToken)`; `long next = request.ExpectedVersion ?? current;` (the concurrency check stays for a non-null expected version); empty batch returns `AppendResult.Create(current + 1, current)` semantics with `request.ExpectedVersion ?? current`.
  - `return AppendResult.Create(guids, firstAssigned, next)` where `firstAssigned = (request.ExpectedVersion ?? current) + 1` (read the `AppendResult.Create` overloads and use the `(eventIds, first, last)` one).
  - reads: `e.StreamVersion >= request.FromVersion`, `e.Sequence >= request.FromPosition`; `Take` only when `MaxCount > 0` (build the query in two steps: `IDataQueryBuilder`/`DataQuery` fluent chain assigned to a variable, `.Take` conditionally — read `DataQuery` to use its exact builder type).
  - every read path, `StreamExistsAsync`, `GetStreamVersionAsync` (via `GetStreamVersionCoreAsync(…, includeDeleted: false)`), both subscriptions and `GetLatestSnapshotAsync` add `&& e.Status != DeletedStatus` where `private const string DeletedStatus = nameof(EventStatus.DELETED);` (subscriptions: in their query lambdas).
  - soft delete: `.SetProperty(e => e.Status, DeletedStatus).SetProperty(e => e.DeletedOn, DateTime.UtcNow)`; hard delete: also `_snapshotRepository.DeleteAsync(DataQuery.For<TDataEventSnapshot>().Where(s => s.OwnerId == request.StreamId).Build(), …)`.
  - `GetStreamVersionCoreAsync` projects only what it needs if `DataQuery` supports `Select(e => e.StreamVersion)` with `QueryFirstOrDefaultAsync` (else keep the entity).
  - `AggregateStore.ReadFullStreamAsync`: `FromVersion = 0`.
  - subscriptions keep their `FromVersion - 1` / exclusive "last processed" logic (already inclusive of the start).

- [ ] **Step 4:** `bash $W/green.sh` → 0 warnings, all green (the SQLite store tests of E1 still pass).
- [ ] **Step 5: Commit** "EventStore: versions from the current stream, inclusive reads, delete semantics (System.Events E2a)".

---

### Task 3: Snapshots persist the memento by its own type

**Files:** `System.Events/DomainEvents/ISnapshotEvent.cs` (`SnapshotEvent.StreamVersion`, `ISnapshotEvent.StreamVersion`), `System.Events/Data/DataEventSnapshot.cs` (`[Column("StreamVersion")] public required long StreamVersion { get; init; }` + `IDataEventSnapshot.StreamVersion`), `System.Events/Data/EventConverterSnapshot.cs`, `System.Events/Data/EventStore.cs` (`GetLatestSnapshotAsync` envelope), the three scripts' snapshot table (`"StreamVersion" INTEGER NOT NULL` / `[StreamVersion] BIGINT NOT NULL` / `"StreamVersion" BIGINT NOT NULL`). Test: `System.Events.Tests/SnapshotTests.cs`.

**Interfaces — Produces:** `long ISnapshotEvent.StreamVersion { get; }`; `SnapshotEvent.StreamVersion` (required init); memento name rule `CacheTypeNames.Of(Type)` = `[CacheType]` name else `Type.Name` (internal static helper in System.Events, cached like `EventNameResolver`).

- [ ] **Step 1: Failing tests** (SQLite helper; a test memento and JSON context):

```csharp
[CacheType("Tests.CounterMemento")]
public sealed record CounterMemento(int Count) : IMemento;

public sealed record PlainMemento(string Text) : IMemento;

[JsonSerializable(typeof(CounterMemento))]
[JsonSerializable(typeof(PlainMemento))]
internal sealed partial class SnapshotJsonContext : JsonSerializerContext;
```

  - `Snapshot_RoundTrips_TheMementoByItsOwnType`: register the resolver with `["Tests.CounterMemento"] = typeof(CounterMemento)` and `IJsonSerializerContext` over `SnapshotJsonContext.Default`; `AppendSnapshotAsync(new SnapshotEvent { OwnerId = id, StreamVersion = 49, Memento = new CounterMemento(7) })`; `GetLatestSnapshotAsync(id)` → `((ISnapshotEvent)envelope.Event).Memento` is `CounterMemento(7)`, `StreamVersion` 49, `envelope.StreamVersion` 49, `envelope.EventName` "Tests.CounterMemento".
  - `Snapshot_WithoutCacheTypeAttribute_UsesTheTypeName`: `PlainMemento` stored under "PlainMemento"; resolving it back works when the resolver maps "PlainMemento"; with a resolver lacking it, `GetLatestSnapshotAsync` throws `InvalidOperationException` whose message contains "PlainMemento".
- [ ] **Step 2:** Run; expected: compile error (`StreamVersion` missing) → after adding the property only, the round trip FAILS (memento deserializes as `{}` / NotSupportedException wrapped).
- [ ] **Step 3: Implement.** `EventConverterSnapshot.ConvertEventToData`: `Type mementoType = @event.Memento.GetType(); JsonTypeInfo info = _converterContext.ResolveJsonTypeInfo(mementoType); string data = JsonSerializer.Serialize(@event.Memento, info);` entity `EventName = CacheTypeNames.Of(mementoType)`, `EventData = data`, `StreamVersion = @event.StreamVersion`, `OwnerId`, `KeyId = @event.EventId`, causation/correlation as today. `ConvertDataToEvent`: `Type mementoType = _typeResolver.Resolve(entity.EventName)` (wrap `Resolve` failures in `InvalidOperationException($"The snapshot memento type '{entity.EventName}' is not registered …")`), deserialize to `IMemento`, return `new SnapshotEvent { EventId = entity.KeyId, OwnerId = entity.OwnerId, StreamVersion = entity.StreamVersion, Memento = memento, CausationId = entity.CausationId, CorrelationId = entity.CorrelationId, OccurredOn = entity.CreatedOn }` (read `EventBase` for the settable members). `CacheTypeNames`:

```csharp
internal static class CacheTypeNames
{
	private static readonly ConcurrentDictionary<Type, string> s_names = new();

	/// <summary>The cache name of a type: its <see cref="CacheTypeAttribute"/> name, else its simple name.</summary>
	public static string Of(Type type) =>
		s_names.GetOrAdd(type, static t => t.GetCustomAttribute<CacheTypeAttribute>(inherit: false)?.Name ?? t.Name);
}
```

  `GetLatestSnapshotAsync`: `StreamVersion = last.StreamVersion`, `StreamId = last.OwnerId`, `OccurredOn = last.CreatedOn`, `GlobalPosition = last.Sequence`. Scripts: add the column to each snapshot table.
- [ ] **Step 4:** `bash $W/green.sh` green (0 warnings; the E1 SQLite tests recreate tables from the updated script).
- [ ] **Step 5: Commit** "Persist snapshot mementos by their own type with the stream version (System.Events E2a)".

---

### Task 4: AggregateStore — one append core, no lost events, snapshot policy and restore

**Files:** `System.Events/Domain/AggregateStore.cs`; `System.Events/Domain/SnapshotOptions.cs` (doc: `<= 0` disables). Test: `System.Events.Tests/AggregateStoreSqliteTests.cs` (real `AggregateStore` over the SQLite helper; register `AddXAggregateStore<ProbeCounter>()` — make `ProbeCounter` an `IOriginator` in a new `SnapshotCounter` test aggregate instead of changing `ProbeCounter`), plus the existing `AggregateStoreTransactionTests` must stay green.

**Interfaces — Consumes:** `Aggregate.RestoreStreamPosition(Guid, long)`, `IAggregate.ExpectedStreamVersion` (Task 1); `SnapshotEvent.StreamVersion` (Task 3); inclusive reads (Task 2).

- [ ] **Step 1: Failing tests:**
  - `Append_FailsThenRetry_SavesTheEvents`: a publisher that throws once (`ThrowOnceDomainConsumer` registered as `IEventConsumer<ProbeCounted>`), increment twice, `AppendAsync` throws, `AppendAsync` again succeeds → `ReadAsync` returns `Count == 2`, stream version 1.
  - `Append_PublisherThrows_RetrySavesEventsAndIntegrationEventsOnce` (Review Focus 1): add a pending integration event before the first append; after the retry the outbox holds it exactly once.
  - `Append_IntegrationEventsWithoutDomainEvents_AreEnqueued`: `AppendAsync(new ProbeCounter { … with no events }, [new InboxProbeEvent()])` → outbox has 1.
  - `Append_ConsumerAddsPendingIntegrationEvent_LandsInThisOutbox`: a domain consumer adds to `IPendingIntegrationEvents` during publish, using the integration-events overload → outbox has both.
  - `Snapshot_TakenWhenTheAppendCrossesABoundary`: `SnapshotFrequency = 3`, append 2 events then 2 events (versions 0-1, 2-3) → a snapshot exists after the second append (crossed 3); with frequency 3 and appends of 2+1 (0-1, 2) → none yet.
  - `SnapshotFrequencyZero_DisablesSnapshots`: frequency 0 → appends succeed, no snapshot, no `DivideByZeroException`.
  - `ReadAsync_FromASnapshotThenItsTail`: frequency 2, append 3 events (0,1,2 → snapshot at crossing 2), append 1 more; new store `ReadAsync` → `Count == 4`, `StreamVersion == 3`, `StreamId` set, and the aggregate's `Restore` did **not** set `StreamId`/`StreamVersion` (the test memento carries only the count).
- [ ] **Step 2:** Run; record the failures (events lost / Empty result, outbox missing, snapshot never at crossing, DivideByZero, replay double-counting or not found).
- [ ] **Step 3: Implement** the single core (both public overloads call it; overload 1 passes an empty integration list):

```csharp
	private async Task<AppendResult> AppendCoreAsync(TAggregate aggregate, IReadOnlyCollection<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken)
	{
		IReadOnlyCollection<IDomainEvent> pending = aggregate.GetUncommittedEvents();
		if (pending.Count == 0 && integrationEvents.Count == 0 && _pendingIntegrationEvents.Snapshot().Count == 0)
		{
			return AppendResult.Empty;
		}

		IDomainEvent[] enriched = [.. pending.Select(_eventEnricher.Enrich)];
		IIntegrationEvent[] drained = [];
		IDataTransaction transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
		await using (transaction.ConfigureAwait(false))
		{
			try
			{
				AppendResult result = AppendResult.Empty;
				if (enriched.Length > 0)
				{
					result = await _eventStore.AppendToStreamAsync(new AppendRequest
					{
						StreamId = aggregate.StreamId,
						Events = enriched,
						ExpectedVersion = aggregate.ExpectedStreamVersion,
					}, cancellationToken).ConfigureAwait(false);

					await AppendSnapshotIfDueAsync(aggregate, aggregate.ExpectedStreamVersion, cancellationToken).ConfigureAwait(false);

					foreach (IDomainEvent @event in enriched)
					{
						await _publisher.PublishAsync(@event, cancellationToken).ConfigureAwait(false);
					}
				}

				// Drained after publishing: integration events added by domain consumers belong to this transaction.
				drained = [.. _pendingIntegrationEvents.Drain()];
				IIntegrationEvent[] outgoing = [.. integrationEvents, .. drained];
				if (outgoing.Length > 0)
				{
					await _outboxStore.EnqueueAsync(outgoing, cancellationToken).ConfigureAwait(false);
				}

				await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
				aggregate.MarkEventsAsCommitted();
				if (outgoing.Length > 0)
				{
					_schedulerTrigger.Signal();
				}

				return result;
			}
			catch
			{
				// A failed append leaves the aggregate's events uncommitted and returns the drained integration events,
				// so a retry resends everything.
				if (drained.Length > 0)
				{
					_pendingIntegrationEvents.AddRange(drained);
				}

				// A cancelled operation must still roll back.
				await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				throw;
			}
		}
	}
```

  Keep the existing signal rule of each overload (overload 1 signalled only when integration events were enqueued; overload 2 always): unify on "signal when anything was enqueued" — `outgoing.Length > 0` only — and ledger the ruling (overload 2 signalling without outbox rows woke the scheduler for nothing). `AppendSnapshotIfDueAsync(aggregate, long expectedVersion, ct)`: return when `!_options.IsSnapshotEnabled || _options.SnapshotFrequency <= 0 || aggregate is not IOriginator originator`; `long f = _options.SnapshotFrequency; if ((expectedVersion + 1) / f == (aggregate.StreamVersion + 1) / f) return;` (counting events 1-based: a snapshot when the event count crosses a multiple of f) then append `new SnapshotEvent { EventId = Guid.CreateVersion7(), Memento = originator.Save(), OwnerId = aggregate.StreamId, StreamVersion = aggregate.StreamVersion }`. Delete `ShouldCreateSnapshot`. `ReadAsync`: use the snapshot path only when enabled, frequency > 0 and `typeof(IOriginator).IsAssignableFrom(typeof(TAggregate))`. `ResolveFromSnapshotAsync`: after `Restore`, `if (aggregate is Aggregate concrete) concrete.RestoreStreamPosition(snapshot.OwnerId, snapshot.StreamVersion);` then read from `aggregate.StreamVersion + 1`. Update the `AggregateStoreTransactionTests` fakes if `AppendResult`/`ExpectedStreamVersion` semantics change their expectations (they build `ExpectedVersion` from the request, which is fine).
- [ ] **Step 4:** `bash $W/green.sh` green.
- [ ] **Step 5: Commit** "AggregateStore: one append core that loses nothing on failure; snapshot policy and restore (System.Events E2a)".

---

### Task 5: Publishing — composite + bus, one subscriber, sequential batches, scoped and polymorphic consumers

**Files:** `System.Events/CompositeEventPublisher.cs`, `System.Events/EventPublisherSubscriber.cs`, `System.Events/IEventConsumerWrapper.cs`, `System.Events/IEventConsumerRegistry.cs`, `System.Events/IEventPublisher.cs` (extension), `System.Events/IntegrationEvents/IIntegrationEvent.cs`, `System.Events/IntegrationEvents/IntegrationEventEnricher.cs`, `System.Events/DependencyInjection/IEventExtensions.cs`. Test: `System.Events.Tests/PublishingBehaviorTests.cs`.

**Interfaces — Produces:** `IReadOnlyList<IEventConsumerWrapper> IEventConsumerRegistry.GetWrappers(Type eventType)` (default interface method: `TryGetWrapper` result or empty).

- [ ] **Step 1: Failing tests:**
  - `Composite_WithEventBus_PublishesADomainEventToTheInProcessPublisherOnly`: `AddXEventPublisher()`, `AddXEventBus<RecordingBus>()`, `AddXCompositeEventPublisher()`; publish a `ProbeCounted` → no exception, a subscribed delegate ran, `RecordingBus` received nothing; publishing an `InboxProbeEvent` reaches the bus.
  - `EventSubscriber_AndCompositePublisher_ShareOneInstance`: `AddXEventSubscriber()`, `AddXCompositeEventPublisher()`, subscribe through `IEventSubscriber`, publish through `IEventPublisher` → the handler ran.
  - `PublishMany_PublishesInOrder_OneAfterAnother`: a publisher fake whose `PublishAsync` awaits `Task.Delay(first ? 50 : 0)` and records start/end → order `[a-start, a-end, b-start, b-end]`.
  - `Consumer_WithoutAnAmbientScope_IsResolvedInANewScope`: `BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true })`, a consumer depending on a scoped `ScopedProbe`, publish from the root → no exception, the probe was disposed after the publish.
  - `BaseTypeAndInterfaceConsumers_AreInvoked_MostDerivedFirst_Once`: consumers of `OrderEventBase`, `IIntegrationEvent` and `OrderPlacedProbe : OrderEventBase, IIntegrationEvent` (test types) registered with `AddXEventConsumer<,>`; publish an `OrderPlacedProbe` → log `[placed, base, interface]`, each once.
  - `PolymorphicWrappers_ConcurrentFirstPublish_DispatchOnce` (Review Focus 3): 20 parallel publishes of new `OrderPlacedProbe` instances on a fresh provider → the placed consumer ran exactly 20 times.
  - `Enricher_TakesCorrelationFromTheWrappedDomainEvent`: `new WrappedPlaced(domainEvent with CorrelationId "c-1")` where `WrappedPlaced : IntegrationEvent<ProbeCounted>` → enriched `CorrelationId == "c-1"` with an empty accessor.
  - `SyncSubscriberThatThrows_DoesNotStopTheOthers`: subscribe an `Action<ProbeCounted>` that throws and an async one that records → `PublishAsync` throws, the recorder ran, and a registered DI consumer ran.
- [ ] **Step 2:** Run; record failures.
- [ ] **Step 3: Implement.**
  - `CompositeEventPublisher.PublishAsync`: skip `EventBusPublisher` members when `@event is not IIntegrationEvent`.
  - `AddXEventSubscriber()` / `<TEventSubscriber>`: when `TEventSubscriber` is `EventPublisherSubscriber`, `services.TryAddSingleton<EventPublisherSubscriber>(); services.TryAddSingleton<IEventSubscriber>(sp => sp.GetRequiredService<EventPublisherSubscriber>());` — read how `AddXEventPublisher` registers the concrete singleton and share that exact registration; mark the `lifetime` parameters `[Obsolete("A non-singleton subscriber loses its subscriptions; the lifetime is ignored.")]` by adding lifetime-free overloads and obsoleting the ones with the parameter (keep them forwarding).
  - `IEventPublisherExtensions.PublishAsync(IEnumerable<IEvent>)`: `foreach (IEvent @event in events) await eventPublisher.PublishAsync(@event, cancellationToken).ConfigureAwait(false);` inside the existing try/catch.
  - `EventConsumerWrapper<TEvent>.ConsumeAsync`: if `RequestScopeAccessor.Current is { } provider` iterate as today; else `AsyncServiceScope scope = rootProvider.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope(); await using (scope.ConfigureAwait(false)) using (RequestScopeAccessor.BeginScope(scope.ServiceProvider)) { … }`.
  - `IEventConsumerRegistry`: add `IReadOnlyList<IEventConsumerWrapper> GetWrappers(Type eventType) => TryGetWrapper(eventType, out IEventConsumerWrapper? wrapper) ? [wrapper] : [];`. `StaticEventConsumerRegistry` overrides it: `ConcurrentDictionary<Type, IEventConsumerWrapper[]> _resolved`; `GetOrAdd(eventType, Resolve)` where `Resolve` selects every wrapper whose `EventType.IsAssignableFrom(eventType)`, ordered by: exact type first, then classes by inheritance depth descending (count `BaseType` hops from `wrapper.EventType` to `null`), then interfaces — no `GetInterfaces()`. `CompositeEventConsumerRegistry.GetWrappers`: the dynamic registry's wrappers then the static ones, distinct by `EventType`. `DynamicEventConsumerRegistry`: the default (exact type). `EventConsumerRegistry`: `[Obsolete("Use StaticEventConsumerRegistry; EventRegistryMode.Default now maps to it.")]`, forwarding both members to an internal `StaticEventConsumerRegistry`; `EventRegistryMode.Default` registers `StaticEventConsumerRegistry`.
  - `EventPublisherSubscriber.PublishAsync`: each subscriber invocation `try { tasks.Add(invoker(@event, ct)); } catch (Exception e) { tasks.Add(Task.FromException(e)); }`; then `IReadOnlyList<IEventConsumerWrapper> wrappers = handlerRegistry.GetWrappers(eventType); if (wrappers.Count > 0) tasks.Add(ConsumeSequentiallyAsync(wrappers, @event, ct));` with a private static async method awaiting each wrapper in order.
  - `IIntegrationEvent<out TDomainEvent>`: read the interface; if it has no `TDomainEvent DomainEvent { get; }` member, add it (implemented by `IntegrationEvent<TDomainEvent>.DomainEvent`); make the parameter `out` (every member must use it in output positions only). Enricher: `if (@event is IIntegrationEvent<IDomainEvent> wrapper)`.
- [ ] **Step 4:** `bash $W/green.sh` green; existing publisher tests (`EventPublisher*`, `CompositeEventPublisherTests`, `EventConsumerRegistryTests`) still pass — an assertion that encoded the old exact-type or concurrent behavior is updated only with a ledgered ruling.
- [ ] **Step 5: Commit** "Publishing: composite with a bus, one subscriber, sequential batches, scoped and polymorphic consumers (System.Events E2a)".

---

### Task 6: Inbox key and table scripts

**Files:** `System.Events/Data/DataEventInbox.cs` (`[Key]` on `Consumer`), `System.Events/Data/InboxStore.cs` (insert race), the three scripts; tests in `System.Events.Tests/InboxAndScriptTests.cs`.

- [ ] **Step 1: Failing tests (SQLite):**
  - `TwoInboxConsumers_OfOneEvent_BothReceive`: `ReceiveAsync(e, "billing")` and `ReceiveAsync(e, "shipping")` both return a non-duplicate status; completing one leaves the other receivable.
  - `ConcurrentFirstReceive_IsReportedAsProcessing`: two scopes call `ReceiveAsync(e, "billing")` concurrently (start both, `Task.WhenAll`) → one `ACCEPTED`/new, the other `PROCESSING`, no exception.
  - `SqliteDropScript_DropsTheTables`: run the create script then `GetDropAllTablesScript()` on the "Event" database → `sqlite_master` has no `EventDomain` table.
  - `SqlServerScript_DefaultsMatchTheEntities`: `new SqlServerEventTableScripts().GetCreateAllTablesScript()` contains `[Event].[EventDomain]`, `[EventInbox]`, `[EventOutbox]`, `[EventSnapshot]` and `[CorrelationId] NVARCHAR(100)`, `[EventName] NVARCHAR(500)`, `[StreamName] NVARCHAR(500)`, `[Consumer] NVARCHAR(500)`, `PRIMARY KEY ([KeyId], [Consumer])` for the inbox; `PostgreSqlEventTableScripts` contains `TIMESTAMPTZ` and no `TIMESTAMP ` without `TZ`, and the widths; `SqliteEventTableScripts` inbox has `PRIMARY KEY ("KeyId", "Consumer")`.
- [ ] **Step 2:** Run; record failures (PK violation for the second consumer; raw exception on the race; drop no-op; string assertions).
- [ ] **Step 3: Implement.** `DataEventInbox.Consumer` gets `[Key]` (read `DataEvent.KeyId`'s attributes; composite keys are supported by Xpandables.Data — `DataRecordMetadata.Keys`); scripts: inbox `PRIMARY KEY (KeyId, Consumer)` (drop the column-level `PRIMARY KEY` on `KeyId` and the unique `(KeyId, Consumer)` index), SQL Server defaults `EventDomain/EventInbox/EventOutbox/EventSnapshot` (match `IEventTableScriptProvider`'s defaults), SQLite drop `$$"""`, widths 100/500/500/500 in SQL Server and PostgreSQL, PostgreSQL `TIMESTAMP` → `TIMESTAMPTZ` everywhere. `InboxStore.ReceiveAsync`: wrap the insert in `try { … } catch (DbException) { re-read the (KeyId, Consumer) row with the same query; if it exists return new InboxReceiveResult(@event.EventId, EventStatus.PROCESSING); throw; }`.
- [ ] **Step 4:** `bash $W/green.sh` green.
- [ ] **Step 5: Commit** "Inbox key per consumer; table scripts match the entities (System.Events E2a)".

---

### Task 7: System.Events.IntegrationTests (SQL Server, PostgreSQL)

**Files:** create `System.Events.IntegrationTests/System.Events.IntegrationTests.csproj` (copy of `System.Data.IntegrationTests.csproj`: `IsAotCompatible false`, packages Microsoft.Data.SqlClient 6.1.1, Npgsql 9.0.3, Testcontainers.MsSql/PostgreSql 4.6.0, xunit 2.9.3, runner 4.0.0, Test.Sdk 18.9.0, coverlet; ProjectReferences System.Events and System.Generators as analyzer with `ReferenceOutputAssembly="false"`), `Support/EventsDatabaseFixture.cs` (abstract: start container, create the `Event` schema's tables from the provider's script with default arguments, expose a `ServiceProvider` built like the SQLite helper with `data.UseDataSource(<provider factory>.CreateDataSource(connectionString), dialect)`), `SqlServerEventsFixture`/`PostgreSqlEventsFixture`, `EventsCycleTests.cs` (one abstract test class with two `IClassFixture` subclasses), add the project to `Xpandables.Net.slnx`.

- [ ] **Step 1: Tests:** per provider: `Script_CreatesTheTablesTheStoresUse` (the cycle: append 2 events with a 101-char-free 100-char correlation id, read them back inclusive, snapshot round trip, outbox enqueue/dequeue/complete, two-consumer inbox receive, soft delete hides, hard delete removes snapshot), `CorrelationIdOfOneHundredCharacters_IsStored`, `UtcTimestamps_RoundTripAsUtc` (PostgreSQL: set the session `TimeZone` to `'Europe/Paris'` in the connection string `Timezone=Europe/Paris` and assert `OccurredOn` read back equals the written UTC instant).
- [ ] **Step 2:** Run `bash $W/integration.sh`. Expected: all pass against the Task 6 scripts (they are the RED→GREEN of Task 6 on real servers; if a script error appears, fix the script in this task and ledger it).
- [ ] **Step 3: Commit** "Run the event stores against SQL Server and PostgreSQL (System.Events E2a)".

---

### Task 8: Documentation

- [ ] System.Events README: correct the samples naming removed APIs (`AggregateStateAbstract`, `IAggregateState`, positional `ReadStreamRequest(...)`, events without `StreamId`) — read the current types and rewrite those samples to compile; add Snapshots (`IOriginator`, `[CacheType]` mementos, the JSON context must know the memento type, `SnapshotFrequency <= 0` disables), inclusive reads, polymorphic consumers, the inbox per consumer.
- [ ] BREAKING-CHANGES `## 10.1.0` sections: *AggregateStore appends (no lost events; one append path; integration events without domain events; snapshot crossing rule; `SnapshotFrequency <= 0` disables)*, *Aggregate event versions (handler-raised events, replay guard, `ExpectedStreamVersion`)*, *Snapshots persist the memento by its own type (`StreamVersion` column; existing `{}` rows must be deleted)*, *EventStore reads inclusive, `ExpectedVersion = null`, `AppendResult`, deletes*, *Publishing (composite + bus, one subscriber, sequential batches, scoped and polymorphic consumers, `EventConsumerRegistry` obsolete)*, *Inbox key per consumer and table scripts*.
- [ ] MIGRATION `## Migrating to Xpandables.Events 10.1.0`: rows for the behavior changes and per-dialect `ALTER` statements (SQL Server, PostgreSQL, SQLite: snapshot `StreamVersion` column with a default of 0, column widths, `TIMESTAMPTZ` conversion `ALTER COLUMN … TYPE TIMESTAMPTZ USING … AT TIME ZONE 'UTC'`, inbox PK change, deleting `{}` snapshot rows).
- [ ] CHANGELOG `### Xpandables.Events — E2a` above `### Xpandables.Events — E1`.
- [ ] pending-adjustments: AspNetCore.Net row "`EventContextMiddleware` copies an unbounded `X-Correlation-Id` header; cap it at 100 characters (the column width)".
- [ ] `docs/superpowers/backlog/2026-09-29-system-events-e2.md`: E2a done; E2b and E2c scopes (from the spec's Out of scope) and the minor domain findings.
- [ ] grep that no doc outside history files still shows `AggregateStateAbstract`, `IAggregateState` or `.AddXEventConsumerInboxBehavior`; `bash $W/green.sh` green. Commit "Document the System.Events review E2a".

---

### Task 9: Dependents

- [ ] Build System.Data, System.Net, System.Handlers, AspNetCore.Net, AspNetCore.AsyncPaged, AotProbe (as in E1 Task 6) and run Data/Handlers tests; expected: as before (AspNetCore.* and AotProbe only on recorded rows); a new error becomes a pending-adjustments row. Ledger.
