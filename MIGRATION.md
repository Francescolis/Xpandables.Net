# Migration Guide: Architectural Enhancements (v2.0)

## Migrating to Xpandables.Net 10.1.0

| Removed / changed | Use instead |
|---|---|
| `AddXServiceExports`, `IAddServiceExport`, `AddServiceExport`, `ExportOptions`, `RecursiveDirectoryCatalog` (MEF) | Implement `IAddService` (or derive `AddService`) and call `services.AddXServicesGenerated(configuration)` (Xpandables.Net brings the generator) |
| `AddXServices(assemblies)` (reflection) | `services.AddXServicesGenerated(configuration)` |
| `CacheTypeResolver.RegisterAssemblies(...)`, `AddXCacheTypeResolver()` | `[CacheType("name")]` on the types + `services.AddXCacheTypesGenerated()`; or register `new CacheTypeResolver(map)` yourself |
| A null argument to an `…Async` method of Xpandables.Net (`MapAsync`, `BindAsync`, `EmptyAsync`, `SelectAsync`, `SelectManyAsync`, `FirstOrEmptyAsync`, `TryAsync`) observed as a faulted task | Catch `ArgumentNullException` at the call |
| `ElementCollection` struct, `ElementCollection.Empty`, implicit conversion to `ReadOnlyDictionary` | `ElementCollection` is a class: create with `[]`, convert with `ToReadOnlyDictionary()`; it can now be `null` |
| `ConcurrentElementCollection` | `ElementCollection` (thread-safe) |
| `ChangeTypeNullable` | `T.Parse` / `T.TryParse` through `IParsable<T>` / `ISpanParsable<T>`, or `JsonSerializer` with a `JsonTypeInfo<T>` |
| `StaticConfiguration` | Build `IConfiguration` in the host (`WebApplication.CreateBuilder`, `Host.CreateApplicationBuilder`) |
| `DateOnlyJsonConverter`, `TimeOnlyJsonConverter` (+ nullable variants) | Nothing: System.Text.Json handles `DateOnly` / `TimeOnly` natively (ISO 8601) |
| Open-generic `XTryDecorate<TService, TDecorator, TMarker>` / `XTryDecorate(Type, Type, Type)` | Closed-type `XTryDecorate<TService, TDecorator>` per service |
| `GetException` / `GetHttpStatusCode` mappings | See BREAKING-CHANGES.md 10.1.0: unmatched codes now use `HttpRequestException(message, inner, statusCode)` |
| `TextCryptography` values encrypted before 10.1.0 | Re-encrypt: key derivation now uses 600 000 PBKDF2 iterations |
| `Optional.Some<string?>(null)` reporting a value (`IsEmpty == false`, `Value` throwing) | `Optional.Some(null)` is now empty (`IsEmpty == true`); represent "present but null" with a sentinel value or a dedicated type |
| `int value = optional;` (implicit `Optional<T>` → `T` conversion) | `int value = (int)optional;` or `optional.Value` |
| `Optional` as a record struct (`new Optional()`, `default(Optional)`, a variable typed `Optional`) | `Optional` is a static factory class (`Optional.Some(...)`, `Optional.Empty<T>()`); remove the struct usages |
| `operator <`, `<=`, `>`, `>=` between `Optional<T>` and `T` | removed; use `optional.CompareTo(value)` or `optional.CompareTo(Optional.Some(value))` (recompiling with a `T` that is an interface fails with `CS0019`, it is not source-compatible in that case) |
| `IStructuralComparable.CompareTo(object, comparer)` ignoring the `comparer` argument | the `comparer` is honoured; pass `Comparer<T>.Default` to reproduce the previous ordering, and pass a non-null comparer (`null` now throws `ArgumentNullException`) |
| `string text = entry;` (implicit `ElementEntry` → `string` conversion) | `entry.ToString()` for the `"key: values"` display text; `entry.Values` (a `StringValues`) for the value |
| `new QueryableEmpty<T>()` | `Array.Empty<T>().AsQueryable()` |
| `statusCode.IsTooManyRequestsOfficial` | `statusCode.IsTooManyRequests` |
| `ResultException.GetObjectData(SerializationInfo, StreamingContext)` / its serialization constructor | removed (`BinaryFormatter`-era `ISerializable`); serialize `ResultException.Result` with `ResultJsonContext` instead |
| `json.DeserializeAnonymousType(sample, options)` | `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` with a named type in a `JsonSerializerContext` |
| `TextCryptography.Decrypt` with an empty `EncryptedValue.Value` returning `""` | throws `CryptographicException`; treat an empty cipher text as invalid input |
| `MimeTypes.GetMimeType("REPORT.PDF")` returning `null` (case-sensitive lookup) | now returns `"application/pdf"`: extensions match case-insensitively and `MimeTypes.Mappings.Comparer` is `StringComparer.OrdinalIgnoreCase` |
| An `Optional<T>` converter built by reflection for a custom `T` (`NotSupportedException` now when not generated) | Name the `Optional<T>` in a project that references Xpandables.Net (it is generated), or call `OptionalJsonConverters.Register<T>()`; fix `XOJ001` by making `T` reachable |
| `DefaultJsonSerializerContext` / `AddXJsonSerializerContext()` over options without a resolver (`InvalidOperationException` now) | `options.TypeInfoResolverChain.Add(AppJsonContext.Default)` (and the library contexts you use), or `TypeInfoResolver = new DefaultJsonTypeInfoResolver()` to opt into reflection |
| A manual `Xpandables.Generators` reference added for Xpandables.Net | Remove it: Xpandables.Net brings it |

See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md) 10.1.0 for the full rationale behind each row, and
[docs/superpowers/pending-adjustments.md](./docs/superpowers/pending-adjustments.md) for the adjustments still
pending in other libraries of this repository.

---

| `new MultipleValidationException(info, context)` / `exception.GetObjectData(info, context)` (BinaryFormatter serialization) | Removed: serialize `ValidationResults` yourself (System.Text.Json) and build the exception with `new MultipleValidationException(results)` |

## Migrating to Xpandables.AsyncPaged 10.1.0

| Changed | Do instead |
|---|---|
| Named arguments with the old parameter names no longer compile: `other:` (set operations, `*By`, `Zip`, `Concat`), `comparer:` on `AggregateBy`/`CountBy`, `selectorAsync:`, `collectionSelector:`/`asyncCollectionSelector:` on `SelectMany`, a receiver named `source:` on `Concat`/`Except`/`Intersect`/`Union`/`*By`/`Zip`/`Join`/`GroupJoin`/`LeftJoin`/`RightJoin` | Use the `System.Linq.AsyncEnumerable` names: `second:`, `keyComparer:`, `selector:`, `first:`/`outer:` (see the rename table in BREAKING-CHANGES.md) |
| `ArgumentNullException.ParamName` was `source`, `other`, `selectorAsync`, …; key selectors were validated before the source | `ParamName` is the BCL name (`first`, `second`, `outer`, `selector`, …) and the source is validated first; update code or tests that inspect it |
| `Take`/`TakeLast` with a negative count threw `ArgumentOutOfRangeException`; `Skip`/`SkipLast` threw too | `Take`/`TakeLast(-n)` yield an empty sequence, `Skip`/`SkipLast(-n)` return the source; validate the count yourself where a negative value is a bug |
| Ordering called key selectors and comparers about 2·n·log n times; `ThenBy`'s key ran only to break ties | Each key runs once per element, `ThenBy`'s for every element: make secondary keys total (no throwing on elements that never tie) and free of side effects |
| `Except`/`ExceptBy` enumerated `second` first; `Join`/`GroupJoin`/`LeftJoin` enumerated `inner` first; `RightJoin` enumerated the paged source first | The receiver (for `RightJoin`: `inner`) is pulled first, and an empty one never enumerates the other sequence: do not rely on the other sequence being enumerated |
| `GroupBy` threw on a `null` key; the join operators threw on `null` keys | A `null` key forms its own group; `null` keys never match (`GroupJoin`: empty group, `LeftJoin`: `(outer, default)`, `RightJoin`: `(default, inner)`); filter `null` keys first if you relied on the exception |
| Synchronous `AggregateBy` with a `null` key threw `InvalidOperationException` | Catch `ArgumentNullException` (`ParamName` `"key"`) |
| `GroupBy` groups were records (value equality) over a mutable `List<T>`, also passed to `resultSelector` | Groups use reference equality and are read-only (`NotSupportedException` on mutation): copy with `[.. group]` before mutating, compare keys and contents explicitly |
| A `SelectMany` selector returning `null` threw `InvalidOperationException` | It throws `NullReferenceException`: return an empty collection instead of `null` |
| `Take(Range)` with a from-end index buffered the whole source; `1..3` pulled one element too many | Streams with a bounded look-ahead; nothing to change unless you counted source pulls |
| `paged.OrderBy(async (x, ct) => …)` returned `IOrderedAsyncEnumerable<T>` (it bound the BCL) | Returns `IOrderedAsyncPagedEnumerable<T>`: type the variable `var` or `IOrderedAsyncPagedEnumerable<T>` |
| Operator results never disposed their paged source | Disposing a result disposes its source: when several results share one source, dispose the source once after every branch is done, not each branch |
| `AsyncPagedEnumerable.Create(source)` / `source.ToAsyncPagedEnumerable()` without a pagination factory reported `PageSize` = item count and `CurrentPage` 1 | Reports `Pagination.FromTotalCount(count)` (`PageSize` and `CurrentPage` 0, `TotalPages` null, `IsLastPage` and `IsPaginated` false): read `TotalCount`, or pass a pagination factory to report pages |
| `MaterializeAsync()` reported `PageSize` = item count and `CurrentPage` 1 | Reports `Pagination.FromTotalCount(count)` (`PageSize` and `CurrentPage` 0): read `TotalCount`, or call `MaterializeAsync(pageSize, currentPage)` to describe a page |
| `WindowedMin`/`WindowedMax` threw `NullReferenceException` on `null` values | `null` is the smallest value (`Comparer<T>.Default`); filter nulls or pass an `IComparer<TValue>` |
| `AsyncPagedEnumerable.Create(query, null)` / `Create(query, null, null)` compiled | Ambiguous (CS0121) since the async-count overload exists: write `Create(query, cursorOptions: null)` or drop the argument |
| `WithManualPagination(enumerable: p)` (also `WithPageAwarePagination`, `WithItemAwarePagination`) | The receiver is named `source`; the aliases `WithNoStrategy`/`WithPerPageStrategy`/`WithPerItemStrategy` still work but are hidden — prefer the three `With*Pagination` methods |
| Disposing a `WithStrategy` view left the shared source alive | A view and its original share one source: disposing either disposes it, so dispose only once every view derived from it is done |
| Enumerating a factory-less source while its pagination was being computed read the source twice | Enumeration waits for the pending pagination and both see the same single pass; nothing to change for a well-behaved `IAsyncEnumerable<T>` |
| The `Stream` overloads of `JsonSerializer.DeserializeAsyncPagedEnumerable` returned an `AsyncPagedEnumerable<T?>` that did not own the stream | They return an owning `IAsyncPagedEnumerable<T?>` that disposes the stream with the sequence: depend on the interface, drop casts to the concrete type, and do not dispose the stream before the sequence |
| `JsonSerializer.SerializeAsyncPaged` only advanced the pipe at each `FlushStrategy` batch, so nothing reached the reader before the end | It flushes the pipe at every batch and stops when the reader completes; nothing to change for callers of the public APIs |
| `Dispose()` of a derived sequence did not release a source that is only `IAsyncDisposable` | It never blocks: it releases the source through `DisposeAsync()` and returns; `await DisposeAsync()` when the release must be complete or its failure observed |

See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md) 10.1.0 for the rationale of each row.

---

This guide documents breaking changes introduced in version 2.0 of Xpandables.Net, which includes comprehensive architectural enhancements to the Result pattern, REST response handling, and ADO.NET repository infrastructure.

## Migrating to Xpandables.Events 10.1.0

| Changed | Do instead |
|---|---|
| Reading a stream "after" a version (`FromVersion` / `FromPosition`) | Reads are inclusive: pass the version + 1 |
| A consumer of a base type or interface that must not receive derived events | Register it for the concrete event type |
| `AddXEventSubscriber(lifetime)` | `AddXEventSubscriber()` (a single instance shared with the publisher) |
| Snapshots | Mark mementos `[CacheType]`, add them to the JSON context, add the `StreamVersion` column, delete old snapshot rows |
| `AddXEventTypes(assemblies)` (removed) | `services.AddXCacheTypesGenerated()` (generated; the event name is `[EventName]`, else the type name) |
| `AddXEventConsumers(assemblies)` (removed) | The generated `services.AddX{Assembly}EventConsumers()`, or `AddXEventConsumer<TEvent, TConsumer>(factory: null)` per consumer |
| A non-sealed consumer, or a consumer with a non-abstract subclass, that the scan skipped | It is registered now (both classes of a hierarchy, each receiving the event): make the base abstract, or keep the interface on one class |
| Catching the provider's exception (`SqlException`, `AggregateException`) for a lost append race under SQL Server SNAPSHOT | Catch `EventStreamConcurrencyException`; its `ActualVersion` is `long?` (`null` when the snapshot or a rolled-back transaction hides the version) |
| A consumer registered twice with `AddXEventConsumer`, or with a factory after `AddX{Assembly}EventConsumers()` | It is registered once: with a factory, the factory is used |
| `AddXEventConsumerInboxBehavior()` (removed) | Nothing with the generated method (it wraps inbox consumers); by hand `AddXInboxEventConsumer<TEvent, TConsumer>()` |
| `AddXEventConverters(assemblies)` | `AddXEventConverters()` for the built-in converters; `AddXEventConverter<TDataEvent, TEvent, TConverter>()` for a custom one |
| `On<TEvent>(Delegate)` / `On(Type, Delegate)` in an aggregate | `On<TEvent>(Action<TEvent>)` |
| An open consumer (`Audit<TEvent>`) receiving events of other assemblies | The generated method closes it over its own assembly's events only; register the others by hand: `AddXEventConsumer<OrderPlaced, Audit<OrderPlaced>>(null)` |
| A custom entity given to `AddXEventStore<,>()`, `AddXOutboxStore<>()`, `AddXInboxStore<>()` | Mark it `[DataRecord]` |
| SQLite tables created by the 10.0 `SqliteEventTableScripts` | Default `Sequence` to 0; add `EventName` to the inbox table; attach the database as `Event` |

Existing event tables (created by the 10.0 scripts) need these changes. Back up first; run each block once.

```sql
-- SQL Server. The 10.0 script's default table names were DomainEvents/InboxEvents/OutboxEvents/SnapshotEvents:
-- rename them to the entities' names (skip for tables created with explicit names that already match).
EXEC sp_rename '[Event].[DomainEvents]', 'EventDomain';
EXEC sp_rename '[Event].[InboxEvents]', 'EventInbox';
EXEC sp_rename '[Event].[OutboxEvents]', 'EventOutbox';
EXEC sp_rename '[Event].[SnapshotEvents]', 'EventSnapshot';
ALTER TABLE [Event].[EventSnapshot] ADD [StreamVersion] BIGINT NOT NULL CONSTRAINT DF_EventSnapshot_StreamVersion DEFAULT 0;
-- every event table: CausationId/CorrelationId NVARCHAR(100), EventName NVARCHAR(500)
ALTER TABLE [Event].[EventDomain] ALTER COLUMN [CausationId] NVARCHAR(100) NULL;
ALTER TABLE [Event].[EventDomain] ALTER COLUMN [CorrelationId] NVARCHAR(100) NULL;
ALTER TABLE [Event].[EventDomain] ALTER COLUMN [EventName] NVARCHAR(500) NOT NULL;
DROP INDEX [IX_DomainEvents_StreamName] ON [Event].[EventDomain];  -- the index on the column being widened (its 10.0 name)
ALTER TABLE [Event].[EventDomain] ALTER COLUMN [StreamName] NVARCHAR(500) NOT NULL;
CREATE INDEX [IX_EventDomain_StreamName] ON [Event].[EventDomain] ([StreamName]);
ALTER TABLE [Event].[EventInbox] ALTER COLUMN [Consumer] NVARCHAR(500) NOT NULL;  -- after dropping the unique index below
-- inbox key: drop the unique (KeyId, Consumer) index and the primary key on KeyId, then key the table per consumer
DROP INDEX [IX_InboxEvents_EventId_Consumer_Unique] ON [Event].[EventInbox];
DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE type = 'PK' AND parent_object_id = OBJECT_ID('[Event].[EventInbox]'));
EXEC('ALTER TABLE [Event].[EventInbox] DROP CONSTRAINT [' + @pk + ']');
ALTER TABLE [Event].[EventInbox] ADD CONSTRAINT [PK_EventInbox] PRIMARY KEY NONCLUSTERED ([KeyId], [Consumer]);
DELETE FROM [Event].[EventSnapshot];  -- their memento was never written

-- PostgreSQL
ALTER TABLE "Event"."EventSnapshot" ADD COLUMN "StreamVersion" BIGINT NOT NULL DEFAULT 0;
-- every date column of every table (CreatedOn, UpdatedOn, DeletedOn, NextAttemptOn):
ALTER TABLE "Event"."EventDomain" ALTER COLUMN "CreatedOn" TYPE TIMESTAMPTZ USING "CreatedOn" AT TIME ZONE 'UTC';
-- every event table: CausationId/CorrelationId VARCHAR(100), EventName VARCHAR(500); StreamName, Consumer VARCHAR(500)
ALTER TABLE "Event"."EventDomain" ALTER COLUMN "CorrelationId" TYPE VARCHAR(100);
DROP INDEX IF EXISTS "Event"."IX_EventInbox_EventId_Consumer_Unique";
ALTER TABLE "Event"."EventInbox" DROP CONSTRAINT "EventInbox_pkey", ADD PRIMARY KEY ("KeyId", "Consumer");
DELETE FROM "Event"."EventSnapshot";

-- SQLite (the tables live in the database attached as "Event"; run this connected to that database).
-- SQLite cannot change a primary key: rebuild the inbox. Renaming keeps its trigger and indexes attached under their old
-- names, which would stop the script from creating the new ones: drop them first.
DROP TRIGGER IF EXISTS "TR_EventInbox_Sequence";
DROP INDEX IF EXISTS "IX_EventInbox_EventId_Consumer_Unique";
DROP INDEX IF EXISTS "IX_EventInbox_ClaimId";
DROP INDEX IF EXISTS "IX_EventInbox_Processing";
DROP INDEX IF EXISTS "IX_EventInbox_Retry";
DROP INDEX IF EXISTS "IX_EventInbox_Status_NextAttemptOn";
DROP INDEX IF EXISTS "IX_EventInbox_Sequence";
ALTER TABLE "EventInbox" RENAME TO "EventInbox_10_0";
-- now run SqliteEventTableScripts.GetCreateAllTablesScript() (it creates the new EventInbox, its trigger and indexes), then:
INSERT INTO "EventInbox" ("KeyId", "ErrorMessage", "AttemptCount", "NextAttemptOn", "ClaimId", "Consumer", "Status",
    "CausationId", "CorrelationId", "CreatedOn", "UpdatedOn", "DeletedOn", "EventName", "Sequence")
SELECT "KeyId", "ErrorMessage", "AttemptCount", "NextAttemptOn", "ClaimId", "Consumer", "Status",
    "CausationId", "CorrelationId", "CreatedOn", "UpdatedOn", "DeletedOn", '', "Sequence" FROM "EventInbox_10_0";
DROP TABLE "EventInbox_10_0";
ALTER TABLE "EventSnapshot" ADD COLUMN "StreamVersion" INTEGER NOT NULL DEFAULT 0;
DELETE FROM "EventSnapshot";
```

Integration events queued before a failed `AggregateStore` append stay queued for the retry; a custom `IAggregate`
(not derived from `Aggregate`) must return the persisted version from `ExpectedStreamVersion` and set its identity and
version in `Restore`.

```csharp
// before
services.AddXEventTypes(typeof(OrderPlaced).Assembly);
services.AddXEventConsumers(typeof(OrderPlacedConsumer).Assembly);
services.AddXEventConsumerInboxBehavior();

// after (the generators come with Xpandables.Events; add `using System.Events.Generated;` at the top of the file for the
// generated consumer registration)
services.AddXCacheTypesGenerated();
services.AddXMyAppEventConsumers();
```

Delivery (E2b): a broker consumer of inbox consumers catches `InboxEventDeferredException` and does not acknowledge the
message; `SchedulerOptions.BatchSize` is at most 1000; existing outbox and inbox rows need no change (`AttemptCount` still
counts the attempts made; a failed inbox row without `NextAttemptOn` is due at once); `SubscribeToAllStreams` waits
`CommitLag` (5 s) before delivering an event — set `CommitLag = TimeSpan.Zero` for the previous behavior; appends throw
`EventStreamConcurrencyException`, an `InvalidOperationException`.

E2c (registrations and schema):

| Before | After |
|---|---|
| `services.AddXEventStore(factory)` / `AddXOutboxStore(factory)` / `AddXInboxStore(factory)` / `AddXAllEventStores(factory)` | `services.AddXEventUnitOfWork(factory)` and the plain `AddXEventStore()` / `AddXOutboxStore()` / `AddXInboxStore()` / `AddXAllEventStores()` |
| `AddXEventStore<MyDomain, MySnapshot>(factory)` (and the outbox/inbox forms) | `AddXEventStore<EventStore<MyDomain, MySnapshot>>()`, `AddXOutboxStore<OutboxStore<MyOutbox>>()`, `AddXInboxStore<InboxStore<MyInbox>>()` |
| `new EventConsumerRegistry(provider)` | `new StaticEventConsumerRegistry(provider)` |
| `AddXEventSubscriber(ServiceLifetime.X)` | `AddXEventSubscriber()` |

Existing databases: the index block is cheap (run it on each database); the SQL Server key rebuild is optional and heavy.
Until it is run, the SQL Server create script leaves a table that already has a clustered key as it is (it adds the
clustered `Sequence` index only where no clustered index exists).

```sql
-- SQL Server
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventSnapshot_OwnerId_Sequence' AND object_id = OBJECT_ID('[Event].[EventSnapshot]'))
    CREATE INDEX [IX_EventSnapshot_OwnerId_Sequence] ON [Event].[EventSnapshot] ([OwnerId], [Sequence] DESC);
DROP INDEX IF EXISTS [IX_EventDomain_StreamId] ON [Event].[EventDomain];
DROP INDEX IF EXISTS [IX_EventInbox_Status_NextAttemptOn] ON [Event].[EventInbox];
DROP INDEX IF EXISTS [IX_EventOutbox_Status_NextAttemptOn] ON [Event].[EventOutbox];

-- PostgreSQL
CREATE INDEX IF NOT EXISTS "IX_EventSnapshot_OwnerId_Sequence" ON "Event"."EventSnapshot" ("OwnerId", "Sequence" DESC);
DROP INDEX IF EXISTS "Event"."IX_EventDomain_StreamId";
DROP INDEX IF EXISTS "Event"."IX_EventInbox_Status_NextAttemptOn";
DROP INDEX IF EXISTS "Event"."IX_EventOutbox_Status_NextAttemptOn";

-- SQLite (connected to the database attached as "Event")
CREATE INDEX IF NOT EXISTS "IX_EventSnapshot_OwnerId_Sequence" ON "EventSnapshot" ("OwnerId", "Sequence" DESC);
DROP INDEX IF EXISTS "IX_EventDomain_StreamId";
DROP INDEX IF EXISTS "IX_EventInbox_Status_NextAttemptOn";
DROP INDEX IF EXISTS "IX_EventOutbox_Status_NextAttemptOn";
```

```sql
-- SQL Server, optional and heavy: rewrites each table (run in a maintenance window). Repeat for EventOutbox and
-- EventSnapshot; for EventInbox (whose (KeyId, Consumer) key is already non-clustered) run only the DROP INDEX and
-- CREATE UNIQUE CLUSTERED INDEX statements.
-- The clustered index comes before the nonclustered key, so that key is built once (the table's other indexes are
-- rebuilt by each clustered change; drop and recreate them around the block to rebuild them once).
DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE type = 'PK' AND parent_object_id = OBJECT_ID('[Event].[EventDomain]'));
EXEC('ALTER TABLE [Event].[EventDomain] DROP CONSTRAINT [' + @pk + ']');
DROP INDEX IF EXISTS [IX_EventDomain_Sequence] ON [Event].[EventDomain];
CREATE UNIQUE CLUSTERED INDEX [IX_EventDomain_Sequence] ON [Event].[EventDomain] ([Sequence]);
ALTER TABLE [Event].[EventDomain] ADD CONSTRAINT [PK_EventDomain] PRIMARY KEY NONCLUSTERED ([KeyId]);
```

Isolation: on PostgreSQL a lost append race is an `EventStreamConcurrencyException` under READ COMMITTED, REPEATABLE READ
and SERIALIZABLE; on SQL Server under SNAPSHOT isolation the provider's exception surfaces.

E2d: snapshots store the business version, and a soft-deleted stream is a tombstone.

```sql
-- SQL Server
ALTER TABLE [Event].[EventSnapshot] ADD [BusinessVersion] INT NOT NULL DEFAULT 0;
-- PostgreSQL
ALTER TABLE "Event"."EventSnapshot" ADD COLUMN IF NOT EXISTS "BusinessVersion" INTEGER NOT NULL DEFAULT 0;
-- SQLite (connected to the database attached as "Event")
ALTER TABLE "EventSnapshot" ADD COLUMN "BusinessVersion" INTEGER NOT NULL DEFAULT 0;
```

Existing snapshots read back with business version 0, unknown: such a snapshot is ignored and the stream replayed in
full, so the business version is exact; the next snapshot of the aggregate stores it. Code that
reused the id of a soft-deleted stream (appending after its events) now gets `EventStreamDeletedException`: use a new id,
or hard-delete the stream first. A custom `ISnapshotEvent`/`IDataEventSnapshot` implements `BusinessVersion`.

## Migrating to Xpandables.Handlers 10.1.0

| Changed | Do instead |
|---|---|
| A behavior registered twice to run twice per request | Register two distinct behavior types: the same type is registered once |
| `services.AddXHandlersGenerated()` / `services.AddMediator()` and the generated `GeneratedMediator` (Xpandables.Generators) | `services.AddXMediator()` then `services.AddX{Assembly}Handlers(HandlerBehaviors…)` from `System.Handlers.Generated`; the old names are no longer generated |
| The parameterless (open-generic) `AddXExceptionBehavior()` / `AddXAuthorizationBehavior()` / `AddXCachingBehavior()` (removed) | Pass `HandlerBehaviors.Exception \| Authorization \| Caching` to the generated method, or use the closed overloads `AddXExceptionBehavior<TRequest, TResponse>()`, `AddXStreamExceptionBehavior<,>()`, … per request |
| Code compiled against a 10.0 generator output that called `RequestPipelineCache<…>` / `StreamPipelineCache<…>` / `StreamPagedPipelineCache<…>` | Recompile with Xpandables.Generators 10.1.0: those types are internal |
| A custom `HandlerOptions` relying on caching running before authorization | Default order is exception 0, authorization 10, `ValidationBehavior` 20, caching 30, `DataUnitOfWorkBehavior` 40; order behaviors with `PipelineOrder.BehaviorType` |
| `new HandlerOptions { … }` had to set all three collections (`required`) | Set only the ones you change |
| Catching `UnauthorizedAccessException` for an unauthenticated caller | Catch `System.Security.Authentication.AuthenticationException` (401); `UnauthorizedAccessException` (403) now means "authenticated, not allowed" |
| A request with `PolicyName` ran without any policy check | Register an `IPipelinePolicyEvaluator` (ASP.NET Core: bridge to `IAuthorizationService`), or the request is denied |
| Catching `AggregateException` from an exception handler that failed | Catch the handler's own exception type |
| An `IRequestHandlerException` returning a fallback for a cancelled request | The cancellation propagates as `OperationCanceledException`; handle it where the token is cancelled |
| An exception handler that relied on never seeing `ArgumentNullException` | It sees it: rethrow it from the handler |
| Reading `IMemoryCache` directly with `request.CacheKey`; expecting a failed `Result` to be cached | The key is `"{typeof(TRequest).FullName}:{CacheKey}"`; override `ICacheableRequest.ShouldCache` to cache failures |
| A stream handler missing until enumeration; pre-behaviors registered for streams that never ran | `CreateStreamAsync` throws at the call; stream and paged pre-behaviors run before the first item |
| `IRequestProvider.TryGetHandler(Type)` / `TryGetHandler<TResponse>(Type)` returning `Delegate?` (and the stream/paged forms) | `TryGetHandler<TResponse>(Type, out Func<…>?)` and its stream/paged forms; the untyped members are removed |
| A custom `IRequestProvider` implementing only the untyped lookups | Implement the three typed lookups: they have no default implementation any more |
| `AddXRequestHandlers(assemblies)` / `AddXPipelineBehaviors(assemblies)` (removed) | The generated `AddX{Assembly}Handlers(HandlerBehaviors…)` — Xpandables.Handlers brings the generator — or the explicit `AddXRequestHandler<…>()` / `AddXPipelineBehavior<…>()` family |

```csharp
// before
services.AddXRequestHandlers(typeof(GetOrderHandler).Assembly);
services.AddXPipelineBehaviors(typeof(GetOrderHandler).Assembly);
services.AddXExceptionBehavior();
services.AddXAuthorizationBehavior();

// after (the generator comes with Xpandables.Handlers)
services.AddXMyAppHandlers(HandlerBehaviors.Exception | HandlerBehaviors.Authorization);
```

## Migrating to Xpandables.Rests 10.1.0

| Changed | Do instead |
|---|---|
| A request with a `[Rest…]` attribute, or a stream request (error XRR005) | Declare it `partial`, and the types containing it; the "Make partial" code fix does it |
| `services.AddXRestStreamDeserializers(assemblies)` / `AddXRestStreamDeserializers()` | Delete the call: each stream request is its own deserializer |
| An `IRestStreamDeserializer<T>` registered in the container to read a request's elements | Implement `IRestStreamDeserializer<T>` on the request (paged alike) |
| `IRestStreamDeserializerFactory` / `IRestStreamDeserializerProvider` (paged alike) | The request is the deserializer (`request as IRestStreamDeserializer<T>`); elsewhere `new DefaultRestStreamDeserializer<T>()` |
| `new RestResponseStreamComposer(json, provider)` (paged alike) | `new RestResponseStreamComposer(json)`; or register the composers with `AddXRestResponseComposers()` |
| `System.Type IRestRequestStreamPaged.ResultType => typeof(T);` in a paged request | Delete it |
| A request declared in an F# or Visual Basic assembly (no generator) | Implement `IRestAttributeBuilder` on it |
| Two `[Rest…]` attributes on one request (error XRR004; reflection threw) | Keep one |
| A `file`-local request (error XRR002) | Make it internal or public |
| A failed `RestResponse` (504) after cancelling your own token | Catch `OperationCanceledException` |
| A failed result (405 or 500) for a misconfigured request (no JSON metadata, a `Location` that disagrees with the request, an invalid path) | Fix the configuration; `RestConfigurationException` names it |
| A 500 result for a transport failure | Expect 503 (server not reached) or 502 (exchange failed); the `HttpRequestException` is on the result |
| Relying on the `Accept-Language` header sent by default | `services.AddXRestAcceptLanguage()` (sends `CurrentUICulture`) |
| Retried POST or PATCH requests | Add the method to `RestRetryOptions.RetryableMethods` only for idempotent endpoints |
| `provider.GetRestAttribute(request)` / `new RestAttributeProvider(serviceProvider)` | `provider.GetRestAttribute(request, serviceProvider)` / `new RestAttributeProvider()` |
| `new RestClient(requestFactory, responseFactory, httpClient, attributeProvider, options, logger)` | Pass the caller's `IServiceProvider` after `attributeProvider` (the container does it) |
| Disposing the original `RestResponse` after `ToRestResponse<T>()` | Dispose the converted response: it owns the result and the HTTP response now |
| `new RestRequestFactory(composers, logger, interceptors)` / `new RestResponseFactory(composers, interceptors, logger)` | `new RestRequestFactory(logger)` / `new RestResponseFactory()`; register composers and interceptors in the container, and set `Services` on a context you build yourself |
| `RestRequest.Empty` / `RestResponse.Empty` | Create a new instance |
| A request with a body or parameters sent without `AddXRestRequestComposers()` (sent empty) | Call `AddXRestRequestComposers()` (`RestConfigurationException` otherwise) |
| `RestSettings.DataFormat` / `RestAttribute.DataFormat` | Delete it: it never changed the body; JSON is what is sent |
| `RestSettings.ContentType.Json` (and the other constants that repeated the BCL) | `System.Net.Mime.MediaTypeNames.Application.Json` (and its siblings); `Apng`, `JsonHeader`, `XmlHeader` stay |
| `options.LogLevel = RestLogLevel.Debug` | `options.LogLevel = LogLevel.Debug` (`Microsoft.Extensions.Logging`) |
| `.Get(url: "/items")` (named argument) | `.Get(path: "/items")`; `urlFactory:` becomes `pathFactory:` |
| `attribute.IsSecured = true;` after construction, or an interceptor changing `context.Attribute` | Set it in the object initializer; a per-request change is an `IRestAttributeBuilder` on the request |
| `ElementCollection GetHeaders()` in an `IRestHeader` | `IReadOnlyCollection<ElementEntry> GetHeaders()` (returning an `ElementCollection` still works) |
| `new RestResponseContext { …, IsAborted = … }` / `new RestResponseFactory(logger)` | Drop `IsAborted` / `new RestResponseFactory()` |
| A class deriving from `RestResponseContext` | Compose: it is sealed |
| `deserializer.ResultType` on a stream deserializer | `request.ResultType` (`IRestRequestStream<T>`) |
| `new RestPatchComposer()` | `new RestPatchComposer(jsonSerializerContext)`, or `AddXRestRequestComposers()` |
| A PATCH endpoint expecting `application/json` | `[RestPatch("…", ContentType = MediaTypeNames.Application.Json)]` |
| `HttpClientRequestQueryStringExtensions.AddQueryString` / `RestPathStringComposer.AddPathString` | `RestUriExtensions.AddQueryString` / `path.AddPathString(values)` |
| Testing an interceptor abort for 408 | Expect 499 and an `OperationCanceledException` |
| A 2xx result request whose body did not deserialize, read as a success | Expect 502 with the `JsonException` on the result |
| A 500 for a Polly attempt timeout or an open circuit | Expect 504 / 503 |
| `""` as the value of an empty 200 | Expect no value (`GetObjectValue()` is null) |
| A paged JSON body that is a root array | Wrap it as `{"items":[…]}`, or read it with `topLevelValues: true` |
| Testing one value of a list response header (`headers.GetStringValues("Vary").Contains("Origin")`) | Split the received value: `ToElementCollection()` keeps each header line as received |
| An enum value in a PATCH operation | Register the enum in your `JsonSerializerContext` (its naming policy applies) |

## Migrating to Xpandables.AspNetCore.Net 10.1.0

| Changed | Do instead |
|---|---|
| `app.UseXServices(assemblies)` | `app.UseXServicesGenerated()` (or `await app.UseXServicesGeneratedAsync()`), generated in the application |
| `app.UseXServiceExports()` / `UseXServiceExportsAsync(…)`, `IUseServiceExport`, `UseServiceExport` | Implement `IUseService` (or derive from `UseService`) and call `app.UseXServicesGenerated()` |
| `services.AddXMinimalEndpointRoutes(assemblies)` | `services.AddXMinimalEndpointRoutesGenerated()`; keep `app.UseXMinimalEndpointRoutes()` |
| `AddServices(…)` / `UseServices(…)` overrides in an `IMinimalEndpointRoute` | Inject the route's dependencies through its constructor; registrations go to an `IAddService`, startup work to an `IUseService` |
| `HttpContext.GetJsonSerializerOptionsOrDefault()` | `GetJsonSerializerOptions()`, with `AddXJsonSerializerOptions(…)` registered |
| A `Result<MyType>` endpoint under Native AOT failing with "JsonTypeInfo metadata for type … was not provided" | Add `[JsonSerializable(typeof(Result<MyType>))]` to your context, inserted by `AddXJsonSerializerOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default))` |
| `services.AddScoped<IValidator<T>, TValidator>()` for an endpoint argument (never found by the endpoint validator) | `services.AddXValidator<T, TValidator>()` |
| An `IRequiresValidation` endpoint argument without a validator (ran unvalidated) | Register its validator: the endpoint now throws `InvalidOperationException` |
| `services.AddScoped<IPipelineBehavior<TRequest, TResponse>, ValidationBehavior<TRequest, TResponse>>()` (and `DataUnitOfWorkBehavior`) | `AddX{Assembly}Handlers(HandlerBehaviors.Validation \| HandlerBehaviors.DataUnitOfWork)`, or `AddXValidationBehavior<TRequest, TResponse>()` / `AddXDataUnitOfWorkBehavior<TRequest, TResponse>()` |
| An authorization behavior with no `IPipelinePrincipalAccessor` / `IPipelinePolicyEvaluator` | `services.AddXHttpContextPrincipalAccessor().AddXAuthorizationPolicyEvaluator()` |
| A custom header writer or validator registered before `AddXResultHeaderWriter()` / `AddXResultEndpointValidator()` and expected to be replaced | Call the generic overload (`AddXResultHeaderWriter<T>()`, `AddXResultEndpointValidator<T>()`), which replaces |
| A success response expected to carry `application/json` without declaring it | Declare it (`Produces200OK<T>()`, `.Produces<T>(contentType: …)`), or let the framework default apply |
| `HttpContext.GetContentType()` expected to return the first declared content type whatever the status | Declare the content type for each status; otherwise it returns null (`GetContentType(defaultContentType)` supplies a fallback) |
| Problem titles carrying the exception message outside Development | Expect the generic title; the message is shown in Development only |
| A handler returning a failed `Result` inside `DataUnitOfWorkBehavior` whose changes were committed | Nothing to do: they are rolled back now; return a success to commit |
| `using Microsoft.AspNetCore.Mvc…` with `AddXControllerResultMvcOptions()`, `ControllerResultFilter`, `ControllerResultValidationFilterAttribute`, `ToActionResult()`, `ToModelStateDictionary()`, `ModelStateDictionary.ToResult()`, `GetMvcJsonSerializerOptions()` | `dotnet add package Xpandables.AspNetCore.Mvc`; namespaces are unchanged |
| An MVC app relying on `ControllerResultMvcOptions` turning endpoint routing off | Set `options.EnableEndpointRouting = false` yourself if you need it |
| `UseXServicesGeneratedAsync(null)` observed as a faulted task | Catch `ArgumentNullException` at the call |
| Two assemblies whose names map to one identifier (`My.App`, `MyApp`), now warned with `XGN001` | Rename one of them |
| Handlers in a library without ASP.NET Core, with `HandlerBehaviors.Validation` / `DataUnitOfWork` passed to its `AddX{Library}Handlers` (nothing registered) | Pass the flags to the web host's generated `AddX{Host}Handlers(...)`: it closes the behaviors for the library's public marked requests |
| A validated or transactional command without a response (`IRequest`), with no behavior | Nothing to do: `ValidationBehavior<TRequest>` and `DataUnitOfWorkBehavior<TRequest>` are registered by the same flags |
| `IRequiresDataUnitOfWork` on a stream or paged request (warning `XHG004`) | Open the transaction in the handler: a transaction cannot span a lazily enumerated stream |
| A request with `IRequiresValidation` and no validator, passing the behavior unvalidated | Register its validator (`AddX{Assembly}Validators()` or `AddXValidator<TRequest, TValidator>()`): validating it throws otherwise |
| An argument validated only by DataAnnotations attributes, now answered 500 by the endpoint validator | `services.AddX{Assembly}Validators()` (generated: it registers the attribute validator of `T`) |
| Several validators of a type, of which only the first ran at the endpoint | Nothing to do: every one runs; remove those that should not |
| A `Result<string>` endpoint read with `ReadFromJsonAsync<string>()` | Read the body as text (`text/plain`), as for any minimal API returning a string |
| A non-sealed route class with a subclass (now both mapped), or a referenced library's public route you did not want mapped | Make the base route abstract; make the library's route internal |
| A route warning `XSR002` | Make it a public or internal class with a public constructor, not `[Obsolete]` |
| `MvcServiceCollectionExtensions.AddXControllerResultMvcOptions(services)` / `ResultExtensions.ToActionResult(result)` (static calls) | `ControllerResultServiceCollectionExtensions.AddXControllerResultMvcOptions(services)` / `MvcResultExtensions.ToActionResult(result)` |
| `DateOnlyJsonConverter` / `TimeOnlyJsonConverter` added to the HTTP JSON options (old README sample) | Delete them: System.Text.Json reads `DateOnly` and `TimeOnly` natively |
| A client relying on the `WWW-Authenticate` header of a 401 returned as a `Result` | Let the authentication handler challenge (`Results.Challenge()`, or the handler's `OnChallenge` event) |
| Reading the `errors` of a validation error that names no member | It is under the key `$` (it used to be absent) |
| Reading the `errors` of a binding failure (`BadHttpRequestException`) under `"int id"` | Read it under the parameter name, `"id"` |
| An exception handler answering 500 for every exception and relying on it | Map the statuses you want with `ExceptionHandlerOptions.StatusCodeSelector` (kept), or expect the exception's mapped status |
| An exception message expected in `Result.Title` from `Try`/`TryAsync`/`exception.ToResult()` | Pass it: `exception.ToResult(reason: exception.Message)`, where the audience may see it |
| `using` / `Dispose()` on an `EventContextMiddleware` | Remove it: the middleware holds nothing to dispose |
| A correlation header longer than 100 characters (now ignored) | Send a W3C `traceparent` (55 characters) or an identifier of at most 100 visible ASCII characters |
| A paged endpoint (`WithXAsyncPagedSupport<T>()`) under Native AOT failing every endpoint with "JsonTypeInfo metadata for type 'IAsyncPagedEnumerable`1[…]' was not provided" | Add `[JsonSerializable(typeof(IAsyncPagedEnumerable<T>))]` to your context: the Request Delegate Generator resolves every declared return type |

## Migrating to Xpandables.Validations 10.1.0

| Changed | Do instead |
|---|---|
| `services.AddXValidators(assemblies)` | `services.AddX{Assembly}Validators()` (generated in each assembly that declares validators or validated types), or `AddXValidator<T, TValidator>()` |
| `new DefaultValidator<T>()` / `AddXValidator<T, DefaultValidator<T>>()` (DataAnnotations attributes) | Nothing to write: the generated attribute validator of `T`, registered by `AddX{Assembly}Validators()` |
| `services.AddXValidatorFactory()` / `IValidatorFactory` / `ValidatorFactory` | `IValidatorProvider` (`TryGetValidator(Type)`, `TryGetValidator<T>()`, `GetRequiredValidator(Type)`), registered by `AddXValidatorProvider()` or `AddXValidator<T, TValidator>()` |
| `new ValidatorProvider(factory)` | `services.AddXValidatorProvider()`, then resolve `IValidatorProvider` |
| `services.AddXCompositeValidator()` | `services.AddXCompositeValidator<T>()`, or nothing (`AddXValidator<T, TValidator>()` registers it) |
| `public MyValidator(IServiceProvider sp) : base(sp)` and `ServiceProvider` in a `Validator<T>` | Take the services the validator needs in its constructor |
| `IValiadatorExtensions.AddXValidator<…>(services)` (static call) | `ValidatorServiceCollectionExtensions.AddXValidator<…>(services)` |
| A custom validator that repeated a type's DataAnnotations rules (they were skipped next to it) | Remove the repetition: the attributes run too now |
| An `IRequiresValidation` type without any validator (validated as successful) | Register a validator, or remove the marker: validating it throws `InvalidOperationException` |
| A provider registered before `AddXValidatorProvider()` and expected to be replaced | `AddXValidatorProvider<T>()` replaces |
| `Func<T, bool> f = specification;` | `var f = (Func<T, bool>)specification;`; `values.Where(specification)` now compiles |
| A record's positional parameter with `[Required]` expected to be validated | `[property: Required]` (a parameter attribute is not a property attribute, for the BCL as for the generated validator) |
| Error XVA003 on an attribute (the generated code cannot rebuild it) | Make the type it names (the attribute class, a `typeof`, a `[Display]` `ResourceType`) internal or public, accessible from the validated type's project |
| `services.AddTransient<IValidator<T>, TValidator>()` | `services.AddXValidator<T, TValidator>()`: a plain registration is found by neither lookup |
| A validator class that is private nested, file-local or without a public constructor (warning XVA001) | Make it internal or public with a public constructor, or register it by hand |

## Migrating to Xpandables.AspNetCore.Mvc 10.1.0

| Changed | Do instead |
|---|---|
| Relying on 406 for an `Accept` header no formatter serves | `AddControllers(options => { options.RespectBrowserAcceptHeader = true; options.ReturnHttpNotAcceptable = true; })` |
| Reading model-level errors under `""` in a `Result` or its problem details | Read them under `ValidationResultExtensions.ObjectLevelKey` (`$`) |
| Expecting MVC's `ProblemDetailsFactory` response from `[ApiController]` | After `AddXControllerResultMvcOptions()`: `services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = c => new BadRequestObjectResult(c.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>().CreateValidationProblemDetails(c.HttpContext, c.ModelState)) { ContentTypes = { "application/problem+json", "application/problem+xml" } })` |
| Controllers relying on the global `ControllerResultValidationFilterAttribute` | Put `[ControllerResultValidationFilter]` on them (or on a base controller) |

## Migrating to Xpandables.EntityFramework 10.1.0

| Changed | Do instead |
|---|---|
| A delete expected from `Remove()` on an `IEntity` | `IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ExecuteDelete()` (the filter applies to `ExecuteDelete`), or keep the soft delete |
| Dependents expected to be deleted with their soft-deleted principal (cascade) | Remove or soft-delete them yourself: a soft delete leaves them untouched |
| A soft-deleted entity expected to stay in the context (`Find`, `Local`) | Query it with `IgnoreQueryFilters([SoftDeleteQueryFilter.Name])`: it is detached once saved |
| A query that must see soft-deleted rows | `IgnoreQueryFilters([SoftDeleteQueryFilter.Name])` |
| `HasQueryFilter(e => …)` (anonymous) on an `IEntity` type: the model build fails | Name it: `HasQueryFilter("Tenant", e => …)`, and `IgnoreQueryFilters(["Tenant"])` to drop it |
| `catch (InvalidOperationException)` around `SaveChanges` / `SaveChangesAsync` | Catch `DbUpdateConcurrencyException` / `DbUpdateException` |
| A context overriding `ConfigureConventions` | Call `base.ConfigureConventions(configurationBuilder)` |
| A user transaction with a retrying execution strategy | Run the whole transaction inside `context.Database.CreateExecutionStrategy().ExecuteAsync(…)` (EF Core's rule) |
| `IEntityUnitOfWork<TContext>` with a context that is not a `DataContext` | Derive the context from `DataContext` |

## Migrating to Xpandables.Data 10.1.0

| Changed | Do instead |
|---|---|
| A custom builder deriving from `DataSqlBuilderBase` | Derive a `SqlDialectDefinition` (or a built-in: `SqlServerDialect`, `PostgreSqlDialect`, …) and register `new DataSqlBuilder(definition, options)`; see "Custom SQL builders" below |
| `options.UseRelationalNullSemantics = true` | `options.NullSemantics = NullSemantics.CSharp` |
| `query.Where(...);` (the builder mutated in place; warning `XDQ004` now) | `query = query.Where(...);`: every builder method returns a new builder |
| Two `Having` calls, relying on the last one winning | They combine with `AND`: build the single `HAVING` you want |
| Catching the joined-predicate `NotSupportedException` at `Where` | It is thrown at `Build()`/`Select` |
| `Math.Round(x)`, `Math.Round(x, d)` or another midpoint mode in a predicate (`NotSupportedException` now) | `Math.Round(x, MidpointRounding.AwayFromZero)` / `Math.Round(x, d, MidpointRounding.AwayFromZero)` on a `decimal`; round a `double` on the client |
| `e.Status.ToString()` over a numeric enum column other than `== "Name"`, or `+` with a `bool`, date, `double`, `decimal`, `Guid` or enum operand (`NotSupportedException` now) | Compare the enum value; format the value in C# before concatenating |
| Arithmetic on a compiled-query paging slot (`Take(args.Size - 1)`, `Skip((args.Page - 1) * args.Size)`) | Compute the value before binding and pass it as an argument, or use `Page(args.Index, args.Size)` |
| `s.IndexOf(v, start)` in a predicate | Test containment with `s.Substring(start).Contains(v)`, or compute the position on the client |
| `s.Trim('a', 'b')` on MySQL | Trim one character, or trim on the client |
| `SqlFunctions.Exists(text)` with a computed text | A string literal, or `DataQuerySource.Subquery(...)` for a value computed at run time |
| `.Where<A>(...).Where<B>(...)` over two different joined entities (`NotSupportedException` now) | One lambda: `.Where<A, B>((x, a, b) => ... && ...)` |
| A connection string without `Provider=` read through `DataConnectionFactoryProvider` | Add `Provider=<invariant name>` (for example `Provider=Microsoft.Data.SqlClient`) or pass the provider name |
| `Microsoft.Extensions.Configuration`/`.Logging` concretions reached through Xpandables.Data | Reference `Microsoft.Extensions.Configuration`, `Microsoft.Extensions.Logging` or `Microsoft.Extensions.DependencyInjection` explicitly |
| Catching `FormatException`/`OverflowException` from row mapping | Catch `InvalidCastException` (the original is its `InnerException`) |
| `QueryRawAsync<Dto>(sql)` whose columns match no property (an empty object per row before) | Alias the columns to the property names or use `[Column]` |
| A record constructor parameter receiving `NULL` into a non-nullable value type | Declare the parameter nullable |
| An interceptor that threw to veto a command | Validate before calling the repository; interceptor exceptions are traced and ignored |
| Trimming annotations or suppressions added around Xpandables.Data calls | Remove them: nothing in Xpandables.Data requires unreferenced or dynamic code any more |
| An entity or a `QueryRawAsync<T>(sql)` result type used without declaration (`'T' is not a data record` now) | Mark it `[DataRecord]`; for a type you do not own add `[assembly: DataRecord(typeof(T))]` |
| A mapped property whose type is not a column type (`XDR002` at build time) | Mark it `[NotMapped]` |
| A `[ConcurrencyCheck]` column that is not an `int`/`long` version (`XDR004`) | Use an `int`/`long` version, or `[Timestamp]` for a database row version |
| `services.AddXDataRepositories(lifetime, assemblies)` | `services.AddXDataRepositoriesGenerated(lifetime)` in the assembly that declares the repositories |
| A builder overriding `IsDatabaseGeneratedIdentity(PropertyInfo)` | Mark the identity `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]`: the override point is gone with `DataSqlBuilderBase` |
| A class implementing `IDataRepository<T>` or `IDataSqlBuilder` directly | Implement `UpdateAsync(T)`/`DeleteAsync(T)` and `BuildUpdateByKey`/`BuildDeleteByKey` (forward to `DataRepository<T>`/`DataSqlBuilder`) |
| A `Where`/`DataUpdater` written to update one entity by its id | `repository.UpdateAsync(entity)` / `DeleteAsync(entity)`, with `DBConcurrencyException` when the row changed |
| An explicit `Xpandables.Generators` reference added for Xpandables.Data | Remove it: it comes with Xpandables.Data |
| Relying on `QueryRawAsync(sql, selector)` mapping DTO columns by name | The selector now runs on the materialised entity; select the entity's columns |
| A unit of work resolved from DI that you expected to have its own connection | It shares the request's `IDataConnectionScope` with injected repositories; register a repository with a scope factory to give it its own connection |
| `AddXDataUnitOfWork()` relied on to register the logging interceptor | Add `AddXDataCommandInterceptor()` (or `DataBuilder.AddLogging()`) explicitly |
| Code that expected `BeginTransaction(Async)` to throw inside an active transaction | It joins; check `IDataConnectionScope.HasActiveTransaction` to detect nesting; an inner rollback makes the outer commit throw |
| The implicit `IsolationLevel.ReadCommitted` of `BeginTransaction(Async)` | Pass `IsolationLevel.ReadCommitted` explicitly; the default is now the provider's (`Unspecified`) |
| `AddXDataCommandInterceptor<T>()` used to replace an interceptor | It adds `T` to the chain; remove the interceptor you no longer want from the registrations |
| Comparing `DataConnectionFactory.ConnectionString` with the configured text | Compare `DataSource.ConnectionString` (providers may normalise it) |
| Catching `ObjectDisposedException` from a second commit/rollback | Catch `InvalidOperationException` |
| `new DataUnitOfWork(null!, accessor)` | Cast `null` to `IDataConnectionScope` or `IDataConnectionScopeFactory` |
| A `DataUnitOfWork` subclass whose constructor chains to `base(IDataConnectionScopeFactory, …)` | Chain to `base(IDataConnectionScope, …)` and take the scope from DI: the old constructor still opens a second connection |
| `new DataConnectionFactory(provider, connectionString)` created per call | Keep one per database and dispose it: it owns a `DbDataSource` and, with Npgsql and MySqlConnector, a connection pool |
| SQLite inside a `TransactionScope` | Microsoft.Data.Sqlite does not enlist: use a local transaction (`BeginTransactionAsync` outside any `TransactionScope`) |
| Several `AddXData*` calls per database, or keyed registrations assembled by hand | `services.AddXData(data => data.UsePostgreSql(cs).AddRepository<Order>())`, keyed with `AddXData("key", …)` |
| A wrapper type bound through its `op_Implicit` (passed to the provider unchanged now) | Mark it `[DataValue]` (or `[assembly: DataValue(typeof(T))]`); it is then a column, predicate and result type too |
| Reading `DataColumnMetadata.ClrType` as the property type | `ValueType ?? ClrType`: `ClrType` is the primitive of a data-value column |
| An entity whose generated columns you expected to stay unchanged after `InsertAsync(entity)`/`UpdateAsync(entity)` | Copy it first: identity, computed and row-version columns are read back into it |
| `SqlDialectDefinition.WriteInsertWithIdentity` / `SqlIdentityInsert` in a custom dialect | Override `WriteInsertReturning` and `WriteUpdateReturning` (over `SqlInsertReturning`/`SqlUpdateReturning`) |
| `SqlFragment.IsZero` | `IsLiteralZero` |
| Metadata written by hand (`DataRecordMetadata<T>` subclass) | Implement `SetValue(T record, int column, object? value)` |
| `"abc".Contains(o.Code)` (reversed string test, `NotSupportedException` now) | `o.Code.Contains("abc")` for the column test, `SqlFunctions.Like` for a pattern |
| A data value's own `<`/`>` in a predicate (`NotSupportedException` now) | Compare the value property: `o.Rank.Value > rank.Value` |
| `XDR005` (a generated column without a setter) | Give it a setter (`init` or private is enough), or accept that it is not refreshed |
| `XDR006` (two properties mapped to one column) | Rename one property or its `[Column]` |

Results change where they were wrong: string `+`, `Math.Log`, PostgreSQL `Millisecond`/`Second`, SQLite and Oracle case
handling, `enum.ToString() == "Name"`, a text enum column (nullable or not) stores the enum's name, and Oracle compares
`""` as the NULL it stores. Inserts skip `[Timestamp]` and
computed columns; batch inserts are split and run in one transaction; see [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).

### Custom SQL builders

A class deriving from `DataSqlBuilderBase` becomes a dialect definition. Derive from the built-in closest to your
database and override only what differs:

```csharp
// Before
public sealed class MyBuilder : DataSqlBuilderBase
{
    public override SqlDialect Dialect => SqlDialect.SqlServer;
    public override string ParameterPrefix => "@";
    protected override string LimitKeyword => "TOP";
    protected override bool LimitBeforeColumns => true;
    protected override int MaxInClauseValues => 500;
    public override string QuoteIdentifier(string identifier) => $"[{identifier}]";
    protected override string TranslateConcat(string left, string right) => $"({left} + {right})";
    protected override void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy) { /* … */ }
}

// After
public sealed class MyDialect : SqlServerDialect
{
    public override int MaxInClauseValues => 500;

    public override void WriteConcat(SqlWriter writer, SqlFragment left, SqlFragment right) =>
        writer.Write('(').Write(left).Write(" + ").Write(right).Write(')');
}

services.AddSingleton<IDataSqlBuilder>(new DataSqlBuilder(new MyDialect()));
```

| `DataSqlBuilderBase` member | `SqlDialectDefinition` member |
|---|---|
| `Dialect`, `ParameterPrefix`, `QuoteIdentifier`, `LimitKeyword`, `LimitBeforeColumns`, `MaxParametersPerCommand`, `MaxRowsPerInsert`, `MaxInClauseValues`, `ExistsFromClause`, `EscapeStringLiteral` | Same names |
| `TrueBooleanLiteral`, `FalseBooleanLiteral` | `TrueLiteral`, `FalseLiteral` |
| `AppendPaging(sql, skip, take, hasOrderBy)` | `WritePaging(writer, skip, take, hasOrderBy)` (`skip.IsLiteralZero` replaces `IsZeroPagingValue`) |
| `BuildInsertWithIdentity<TData, TIdentity>` | `WriteInsertReturning(writer, SqlInsertReturning)` (and `WriteUpdateReturning` for updates by entity) |
| `RenderInsertBatch` (internal) | `WriteInsertBatch(writer, table, columns, rows)` |
| `TranslateConcat`, `TranslateModulo` | `WriteConcat`, `WriteModulo` |
| `TranslateBitwiseAnd`/`Or`/`Xor` | `WriteBitwise(writer, SqlBitwiseKind, left, right)` |
| `TranslateMathFunction` | `WriteMathFunction` |
| `TranslateStringLength`, `TranslateSubstring`, `TranslateIndexOf` | `WriteLength`, `WriteSubstring`, `WriteIndexOf` |
| `TranslateTrim`/`TrimStart`/`TrimEnd` (both overloads each) | `WriteTrim(writer, SqlTrimKind, operand, characters?, count)` |
| `TranslateStringContains`/`StartsWith`/`EndsWith` | `WriteLike(writer, SqlLikeKind, comparison, operand, pattern, value)` and `EscapeLikePattern` |
| `TranslateDatePart`, `TranslateDateTruncate`, `TranslateDateAdd` | `WriteDatePart`, `WriteDateTruncate`, `WriteDateAdd` |
| `TranslateInCollection` | `WriteCollectionMembership(writer, column, SqlValueSet, options)`, with `writer.WriteInLists` for the `IN` lists |
| `AppendJoins` (SQLite's `RIGHT`/`FULL` check) | `SupportsRightAndFullJoins` |
| `IsDatabaseGeneratedIdentity` | `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]` |
| Every other protected member (`TranslateExpression`, `TranslateBinaryExpression`, `BuildSelectColumns`, `CreateSqlParameter`, bindings, SET clauses, …) | None: the translator is fixed |

A hook writes into the `SqlWriter` and never sees an operand's text: `writer.Write(fragment)` translates it on its
first write and copies it on a later one, and `writer.WriteParameter(name => new SqlParameter { Name = name, … })`
declares a parameter where it is written.

D4: a SQL Server table-valued parameter is configured by the application, which references the provider:

```csharp
options.ConfigureTableValuedParameter = static (parameter, typeName) =>
{
    var sql = (Microsoft.Data.SqlClient.SqlParameter)parameter;
    sql.TypeName = typeName;
    sql.SqlDbType = SqlDbType.Structured;
};
```

SQLite tables are no longer schema-qualified: an application that attaches a database per schema registers
`data.UseSqlDialect(new SqliteDialect { SchemaAsAttachedDatabase = true })`. A savepoint name longer than the dialect
allows (SQL Server 32 characters) is rejected: shorten it.

Oracle: `OracleCommand.BindByName` is no longer set, so ODP.NET binds by position. Generated SQL is written in
parameter order with each placeholder once; raw SQL whose parameters are not in placeholder order, or that repeats a
placeholder, binds the wrong values. Either order raw parameters as their placeholders appear (one each), or turn
name binding on once at start-up:

```csharp
Oracle.ManagedDataAccess.Client.OracleConfiguration.BindByName = true;
```

## Overview of Changes

### Breaking Changes (v1.x → v2.0)

1. **Result Pattern**: Removed implicit `Exception` conversion to `Result<TValue>`
2. **RestResponse**: Removed implicit conversion from `RestResponse` to `RestResponse<TResult>`
3. **Factory Pattern**: `IDataUnitOfWorkFactory.CreateAsync()` returns `ValueTask` instead of `Task`
4. **Repository**: `IDataRepository.InsertAsync<TIdentity>` relaxes generic constraint

### Non-Breaking Enhancements

1. ✅ Added `Result.TryGetValue<TValue>()` for safe type-aware value extraction
2. ✅ Added `Result.Merge(Result other, MergeStrategy)` with configurable merge semantics
3. ✅ Added `IEquatable<Result>` and `IEquatable<Result<TValue>>` for structural equality
4. ✅ Added `ConcurrentElementCollection` for thread-safe metadata scenarios
5. ✅ Improved factory allocation efficiency with `ValueTask`

---

## Breaking Change #1: Result Exception Handling

### ❌ Old Pattern (v1.x)

```csharp
// Implicit exception-to-result conversion
try
{
	var product = await GetProductAsync(id);
	Result<Product> result = product; // Direct assignment
	return result;
}
catch (Exception ex)
{
	// Implicit conversion allowed in older versions
	Result<Product> failureResult = ex; // ❌ NO LONGER WORKS
	return failureResult;
}
```

### ✅ New Pattern (v2.0)

```csharp
// Explicit failure construction required
try
{
	var product = await GetProductAsync(id);
	return Result.Success(product);
}
catch (ValidationException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.BadRequest,
		error: ex.Message);
}
catch (NotFoundException ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.NotFound,
		error: ex.Message);
}
catch (Exception ex)
{
	return Result.Failure<Product>(
		statusCode: HttpStatusCode.InternalServerError,
		error: "An unexpected error occurred");
}
```

### Why This Change?

- **Eliminates Silent Failure**: Explicit construction makes error handling intent clear
- **Improves Debugging**: Stack trace and exception context are preserved via `.WithException()`
- **Type Safety**: Compiler ensures failures and successes are handled distinctly
- **Better Observability**: Exception details can be logged separately from Result metadata

### Migration Checklist

- [ ] Search codebase for `Result<T> =` assignments from catch blocks
- [ ] Replace implicit conversions with `Result.Failure()` or `Result.Failure<T>()`
- [ ] Use `.WithException(ex)` to preserve full exception context if needed
- [ ] Add explicit status codes to failures
- [ ] Update error messages to be user-facing rather than exception messages
- [ ] Run tests to verify all failure paths work

---

## Breaking Change #2: RestResponse Type Conversion

### ❌ Old Pattern (v1.x)

```csharp
// Implicit conversion from RestResponse to RestResponse<T>
RestResponse response = await httpClient.GetAsync(url);

// Implicit conversion - could silently fail
RestResponse<Product> typed = response; // ❌ NO LONGER WORKS
```

### ✅ New Pattern (v2.0)

```csharp
// Explicit validated conversion required
RestResponse response = await httpClient.GetAsync(url);

// Explicit conversion with validation
var typed = response.ToRestResponseValidated<Product>(
	throwOnMismatch: true);  // (default)

// Or with silent fallback
var typedSilent = response.ToRestResponseValidated<Product>(
	throwOnMismatch: false);
```

### Extension Method Details

```csharp
public static RestResponse<TResult> ToRestResponseValidated<TResult>(
	this RestResponse response,
	bool throwOnMismatch = true)
```

**Parameters:**
- `throwOnMismatch`: If `true`, throws `InvalidOperationException` when type mismatch detected
- Default is `true` for fail-fast behavior

**Behavior:**
- Returns `RestResponse<TResult>` with validated type conversion
- Throws `InvalidOperationException` if `throwOnMismatch=true` and types incompatible
- Returns result with default value if `throwOnMismatch=false` and types incompatible

### Migration Checklist

- [ ] Search for `RestResponse<T> =` assignments from non-generic `RestResponse`
- [ ] Replace with explicit `.ToRestResponseValidated<T>()` calls
- [ ] Evaluate error handling: should mismatches throw or use fallback?
- [ ] Add tests for type mismatch scenarios
- [ ] Review REST API contracts to ensure type consistency

---

## Breaking Change #3: Unit of Work Factory Returns ValueTask

### ❌ Old Pattern (v1.x)

```csharp
// Factory returned Task<IDataUnitOfWork>
Task<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);

// Usage
IDataUnitOfWork unitOfWork = await unitOfWorkFactory.CreateAsync(ct);
```

### ✅ New Pattern (v2.0)

```csharp
// Factory now returns ValueTask<IDataUnitOfWork>
ValueTask<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);

// Direct usage - same as before
IDataUnitOfWork unitOfWork = await unitOfWorkFactory.CreateAsync(ct);

// Or explicit ValueTask handling
var valueTask = unitOfWorkFactory.CreateAsync(ct);
if (valueTask.IsCompletedSuccessfully)
{
	unitOfWork = valueTask.Result;
}
else
{
	unitOfWork = await valueTask;
}
```

### Why This Change?

- **Allocation Efficiency**: Eliminates Task heap allocation when result is synchronous
- **Performance**: Reduces GC pressure in high-throughput scenarios
- **Modern .NET**: Aligns with .NET 10 best practices for async APIs
- **Backward Compatible Usage**: `await valueTask` works identically to `await task`

### Migration Checklist

- [ ] Update code calling `CreateAsync()` - should work unchanged with `await`
- [ ] If using explicit Task handling, convert to ValueTask patterns
- [ ] Benchmark to verify performance improvements in your scenarios
- [ ] Ensure no code assumes Task-specific behavior (e.g., `.ContinueWith()`)
- [ ] Update factory mock implementations in tests

### Impact Analysis

**No Impact On:**
- Direct `await` usage (most common pattern)
- LINQ chains with result (e.g., `.Select()`)
- Fire-and-forget patterns (not recommended anyway)
- Exception handling

**Potential Issues:**
- Code explicitly checking `task.IsCompleted` before awaiting
- Custom async utilities expecting Task
- Reflection-based code examining return type

---

## Breaking Change #4: Repository InsertAsync Generic Constraint Relaxed

### ❌ Old Pattern (v1.x)

```csharp
// TIdentity had struct constraint
Task<TIdentity> InsertAsync<TIdentity>(TData entity, CancellationToken cancellationToken = default)
	where TIdentity : struct;  // ← Constraint required

// Only worked with value types
long id = await repo.InsertAsync<long>(product, ct);      // ✅ Works
Guid id = await repo.InsertAsync<Guid>(product, ct);      // ✅ Works
string id = await repo.InsertAsync<string>(product, ct);  // ❌ Compile error!
```

### ✅ New Pattern (v2.0)

```csharp
// TIdentity has no constraint now
Task<TIdentity> InsertAsync<TIdentity>(TData entity, CancellationToken cancellationToken = default);

// Works with both value and reference types
long id = await repo.InsertAsync<long>(product, ct);      // ✅ Works
Guid id = await repo.InsertAsync<Guid>(product, ct);      // ✅ Works
string id = await repo.InsertAsync<string>(product, ct);  // ✅ Now works!
"custom-123" = await repo.InsertAsync<string>(product, ct); // ✅ Now works!
```

### Why This Change?

- **Greater Flexibility**: Supports reference type identities (strings, custom types)
- **Domain-Driven Design**: Allows TypedIds or custom identity objects
- **Backward Compatible**: Existing code using value type identities continues working
- **Modern Patterns**: Aligns with preference for reference-based identities

### Migration Checklist

- [ ] No code changes required in most cases
- [ ] If using custom identity types (reference types), they now compile
- [ ] Verify SQL builder generates correct IDENTITY retrieval for your types
- [ ] Update type constraints elsewhere if copying this pattern

### Custom Identity Type Example

```csharp
// Now possible with v2.0
public class ProductId
{
	public ProductId(string value) => Value = value;
	public string Value { get; }

	public override string ToString() => Value;
}

// Usage
var productId = await repository.InsertAsync<ProductId>(product, ct);
var product = await repository.GetByIdAsync(productId, ct);
```

---

## Non-Breaking Enhancements

### Enhancement #1: TryGetValue<TValue>()

```csharp
// New method for safe type-aware value extraction
bool TryGetValue<TValue>(out TValue? value);

// Usage
var result = new Result<Product> { Value = new Product { Id = 1 } };

if (result.TryGetValue(out Product? product))
{
	Console.WriteLine($"Got product: {product.Id}");
}
else
{
	Console.WriteLine("No value available");
}

// Type mismatch example
if (result.TryGetValue(out string? text))  // Fails - wrong type
{
	// Not executed
}
```

**Benefits:**
- Type-safe extraction without casting
- Avoids exception throwing for value absence
- Supports null values correctly
- High-performance pattern for hot paths

---

### Enhancement #2: MergeStrategy & Merge()

```csharp
// New enum for merge behavior control
public enum MergeStrategy
{
	Concat = 0,         // Merge duplicate keys: combine values
	Replace = 1,        // Replace existing with new value
	KeepExisting = 2,   // Keep existing, discard new value
	Throw = 3           // Throw on duplicate key
}

// New merge method
Result Merge(Result other, MergeStrategy strategy = MergeStrategy.Concat);

// Usage
var base Result = Result.Success("Operation completed");
var additional = new Result()
	.WithError("Warning", "Performance may be degraded");

var merged = baseResult.Merge(additional, MergeStrategy.Concat);
// Errors now contains both: original errors + "Warning"
```

**Merge Behaviors:**
- `Concat`: Merge values for duplicate keys (default)
- `Replace`: New value replaces existing
- `KeepExisting`: Keep original value, ignore new
- `Throw`: Throw `InvalidOperationException` on duplicate

---

### Enhancement #3: Structural Equality

```csharp
// Result now implements IEquatable<Result>
Result result1 = new Result().WithStatusCode(HttpStatusCode.OK);
Result result2 = new Result().WithStatusCode(HttpStatusCode.OK);

Assert.Equal(result1, result2);  // ✅ Now true

// Generic version
Result<string> typed1 = new() { Value = "test" };
Result<string> typed2 = new() { Value = "test" };

Assert.Equal(typed1, typed2);  // ✅ Now true
```

**Equality Considerations:**
- Compares StatusCode, Title, Detail, Location
- Compares Errors, Headers, Extensions collections by content
- Compares Value field (for generic Result<T>)
- Two instances with same content are equal (not reference equality)

---

### Enhancement #4: ConcurrentElementCollection

For multi-threaded scenarios, use `ConcurrentElementCollection` instead of default `ElementCollection`:

```csharp
// Thread-safe collection for concurrent access
var concurrent = ConcurrentElementCollection.With(
	new ElementEntry { Key = "header", Values = new StringValues("value1") });

// Concurrent Add is thread-safe
Task.Run(() => concurrent.Add("concurrent-key", "value"));

// ElementCollection is NOT thread-safe
var notConcurrent = new Result().Errors;  // ElementCollection
// Don't use in multi-threaded scenarios without external locking
```

---

## Migration Timeline

**Phase 1: Preparation (Week 1)**
- [ ] Update all NuGet package references to v2.0
- [ ] Run build and identify all compiler errors
- [ ] Review this migration guide thoroughly

**Phase 2: Update Failure Handling (Week 2)**
- [ ] Search for `Result<T> = ex` patterns
- [ ] Replace with `Result.Failure<T>()` constructions
- [ ] Add appropriate status codes and error messages
- [ ] Run unit tests

**Phase 3: Update REST Response Handling (Week 3)**
- [ ] Search for implicit `RestResponse` conversions
- [ ] Replace with `.ToRestResponseValidated<T>()`
- [ ] Add type mismatch tests
- [ ] Run integration tests

**Phase 4: Factory Updates (Week 4)**
- [ ] Update factory call sites (minimal changes expected)
- [ ] Verify `await` patterns work unchanged
- [ ] Remove any Task-specific code
- [ ] Run performance tests

**Phase 5: Testing & Validation (Week 5)**
- [ ] Run full test suite
- [ ] Perform integration testing
- [ ] Load testing if applicable
- [ ] Production deployment

---

## Troubleshooting

### "CS1929: Instance method not found" on Exception-to-Result

**Problem:**
```csharp
Result<Product> result = exception;  // ❌ CS1929
```

**Solution:**
```csharp
Result<Product> result = Result.Failure<Product>(
	statusCode: HttpStatusCode.InternalServerError,
	error: exception.Message);
```

---

### "CS0029: Cannot implicitly convert type" on RestResponse

**Problem:**
```csharp
RestResponse<int> typed = response;  // ❌ CS0029
```

**Solution:**
```csharp
RestResponse<int> typed = response.ToRestResponseValidated<int>();
```

---

### ValueTask Compatibility Issues

**Problem:**
```csharp
Task<IDataUnitOfWork> task = factory.CreateAsync(ct);  // ❌ Type mismatch
```

**Solution:**
```csharp
// Just use await - works identically
var unitOfWork = await factory.CreateAsync(ct);

// Or if you need the ValueTask:
ValueTask<IDataUnitOfWork> valueTask = factory.CreateAsync(ct);
```

---

## Support

For questions or issues during migration:

1. Check this document's troubleshooting section
2. Review example code in the repository
3. Search GitHub Issues for similar problems
4. Open a new discussion on GitHub

---

## See Also

- [Result Pattern Documentation](./RESULT_PATTERN.md)
- [Security Guide](./SECURITY.md)
- [API Reference](./API_REFERENCE.md)
