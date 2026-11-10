# 10.1.3 plan reconciliation notes (controller)

## From plan H (accepted)
- One gauge `xpandables.events.outbox.rows` tagged pending|parked (no name clash); counted by the relay only while observed, <= every 30 s, via `IOutboxStore.CountPendingAsync` + `CountParkedAsync`.
- Mediator log scope: System.Handlers has no logger; correlation scope opens in ResultLog.Failure / ResultMiddleware (CorrelationId only).
- Consume span starts in InboxEventConsumerBehavior (consumer name known); receiver flows envelope name + trace context via async-local `EventScopes.FlowDelivery`.
- Extra hop: consume span child of publish span, child of stored context — accepted.
- No span on empty polls. Streams not traced (only SendAsync overloads). Lag from envelope.OccurredOn = row CreatedOn (G must map it so).
- tracestate > 256 chars: not stored (traceparent kept). Column TraceState stays 256.

## From plan A
- Accepted: XHG004 becomes Error; exception behavior registered with each exception handler; idempotency behavior opens the transaction and UoW joins it; duplicate detection = rollback + re-read (409 if found) on every dialect; stream pipeline: pre-behaviors after outer behaviors, post-behaviors wrap the sequence; Samples move only builds with 10.1.3 packages (section I).
- CORRECTION (A.3/A.9): do NOT delete the host-side registration of behaviors for referenced libraries (HandlerSourceGenerator.Parser.cs:279-371). XHG005 is reported only when the compilation is an application (OutputKind not DynamicallyLinkedLibrary) that does not reference Xpandables.AspNetCore.Net and has a marked request among the handlers it registers. A library may declare marked requests without AspNetCore.Net; the host referencing AspNetCore.Net registers their behaviors as today.
- G purge of idempotency entries: System.Events cannot reference System.Handlers/AspNetCore.Net. Resolution: G defines `IEventRetentionTask` (System.Events: `string Name`, `ValueTask<int> PurgeAsync(int batchSize, CancellationToken)`) run by EventRetentionService; AspNetCore.Net registers an adapter over `IIdempotencyStore.PurgeExpiredAsync(int, CancellationToken)` when both idempotency and events are registered.

## From plan C
- Accepted: `RestLoggingOptions Logging` group (five existing options moved + LogQueryString); `RestRequestContext.IsAborted` removed (short-circuit = return a response); `RestAuthorizationHandler` → internal DelegatingHandler added by `AddXRestTokenProvider<TProvider>()`; `RestTokenContext(ClientName, Scheme, ForceRefresh)`; an Authorization header already on the message wins over the provider; `Response.Headers` (HttpResponseHeaders?) added, allow-list reads response + content headers; ObjectDisposedException not rethrown; X-Correlation-Id / X-Causation-Id fixed names; Samples changes deferred to section I.
- CORRECTION (C.4): replayability of a stream body is NOT inferred from Content-Length. `IRestStream` exposes `Stream GetStream()` (replacing `GetStreamContent()`); `RestStreamComposer` builds the `StreamContent` itself and records `CanSeek` (and the start position) in the message Options; multipart parts the same way. Retry/401 re-send consult that flag and rewind to the recorded position.

## From plan B (all accepted)
- `EventStreamConcurrencyException` → 409 mapped in AspNetCore.Net HttpResultContext (System.Net cannot see System.Events).
- OCE wrapping TimeoutException keeps 504. `GetException` returns `ResultException` carrying the code for codes without a .NET type (round trip kept). RestClient adds TimeoutException → 408 client-side arm.
- SPEC CHANGE B1: explicit `Result.Success<T>(null)` stays allowed (a success without value: Try/TryAsync, REST 200 with empty body); only the implicit conversion maps null → `Result.NotFound<T>()` (new overload).
- B6: `[JsonPropertyName]` emitted by the validator generator as `$.json_name`; other names through the naming policy (null = camelCase; AspNetCore reads registered JsonOptions). `[RunsAfterFailedAttributes]` compiled into a `RunsAfterFailure` override on a new `AttributeValidator<T>` base.
- B7: only input-formatter errors (`$…` keys) hidden outside Development.
- B13: property stays `CorrelationIdHeaderName`, default `X-Correlation-Id`, setter refuses `traceparent`.
- WeakCacheEntry and StateContext take TimeProvider (public ctor/IsExpired signatures change).

## From plan D (all accepted)
- ICursorTokenProtector protects the whole token; HmacCursorTokenProtector = version|kind|payload|HMAC32; Data Protection protector emits its own blob.
- `Pagination.FromRequest(int? pageSize, string? token, PaginationLimits, ICursorTokenProtector? protector = null)` → `PageRequest(PageSize, Token, Offset)`.
- 400 for CursorTokenException / PageSizeOutOfRangeException is answered by AspNetCore.AsyncPaged itself (no dependency on B4).
- EF overloads (E13) — in System.EntityFramework/AsyncPagedQueryableExtensions.cs, namespace Microsoft.EntityFrameworkCore: `ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource>)` and `(…, CursorOptions<TSource>? cursorOptions)`; LongCountAsync when IAsyncQueryProvider, else AsyncPagedEnumerable.Create(source, cursorOptions); project reference to System.AsyncPaged. Required parameters only (avoid CS0121).
- Keyset selectors given twice (expression + delegate): `WithKey(expr, func)`, `ThenBy(expr, func)`; keyset query ends with Take(pageSize), no Skip; CurrentPage 0.
- Index and Scan treated as projections; unknown root properties skipped only before `items`; Link token parameter `continuationToken` (AsyncPagedLinkOptions), Samples set `after` in section I.

## From plan E
- Accepted: Oracle MaxParametersPerCommand 65535 (+ MaxRowsPerInsert 1000); Oracle TimeSpan/TimeOnly leave DbType unset (ODP.NET binds INTERVAL DAY TO SECOND), DateOnly binds DateTime at midnight; transient codes read from portable surfaces (SqlClient Data["HelpLink.EvtID"], SQLSTATE, MySqlConnector Data["Server Error Code"], ORA-/SQLite message prefixes), derived dialects can override; batches not retried; release only connections the scope opened itself; `DataBuilder.ConnectionRelease(DataConnectionRelease)`; upsert SET rules (versions incremented, [Timestamp] left to DB, no match on token), MySQL conflict key not choosable (documented); `DataBuilder.ValidateOnStart(bool enabled = true)`, named options + ValidateOnStart.
- SPEC CHANGE E3 (retry safety): automatic retry outside a transaction — reads (queries/scalars that return rows or values without side effects issued through the query APIs) on every transient code; writes ONLY on codes that guarantee the statement did not execute (SQL Server 1205, 3960/40001-class, 40501/40613 at connect; PostgreSQL 40001, 40P01, 57P03 at connect; MySQL 1213, 1205; Oracle 60, 8177; SQLite BUSY/LOCKED). Connection-loss codes (MySQL 2006/2013, PostgreSQL 08xxx, SQL Server 10054/-2-style transport) retry reads only; a write surfaces the provider exception. README states it.
- SPEC CHANGE E4 (overlap check): the in-use guard is skipped when the connection string has `MultipleActiveResultSets=True` (read through DbConnectionStringBuilder, no provider reference).
- RECONCILED D4/E13 EF overloads (System.EntityFramework/AsyncPagedQueryableExtensions.cs, namespace Microsoft.EntityFrameworkCore, all parameters required): `ToAsyncPagedEnumerable<TSource>(this IQueryable<TSource> source)`, `(…, PaginationStrategy strategy)`, `(…, CursorOptions<TSource> cursorOptions)`, `(…, CursorOptions<TSource> cursorOptions, PaginationStrategy strategy)`; count with LongCountAsync when the provider is IAsyncQueryProvider, else delegate to AsyncPagedEnumerable.Create. Section D keeps AsyncPaged's `ToAsyncPagedEnumerable(IQueryable, PaginationStrategy strategy = Manual, CursorOptions<TSource>? cursorOptions = null)` parameter list unchanged.

## From plan G
- Accepted: outbox claim as one raw parameterised statement per database (System.Events/Data/OutboxSql.cs) with the same lock hints (correlated NOT EXISTS per key is not expressible in DataQuery); PostgreSQL uses now() (TIMESTAMPTZ); `DeferralCount INT NOT NULL DEFAULT 0` on the outbox; stream id as PartitionKey only for events without NotBefore; `AddXEventConsumer<TEvent,TConsumer>` stays plain (no inbox, documented), generator uses `AddXIntegrationEventConsumer`; envelope TraceParent/TraceState null until H; `EventRetentionOptions.IdempotencyEntries` is a bool.
- RENAME: the pluggable purge is `IRetentionPurge` (G's name) — replaces `IEventRetentionTask` in the plan-A note; AspNetCore.Net registers the idempotency purge over `IIdempotencyStore.PurgeExpiredAsync(int batchSize, CancellationToken)`.
- CORRECTION (G.5/G.7 + inbox): inbox leases, retries and suspension due times also use database time (`DataFunctions.UtcNow()`), not the TimeProvider (InboxStore.cs:101,155,234) — same multi-instance skew risk as the outbox.
- G consumes guessed F names — reconcile against plan F: `DataEventSubscription`, `DataEventSubscriptionDeadLetter`, `IEventSubscriptionStore.ListAsync`/`EventSubscriptionInfo`, `IDataEvent.EventVersion`; and A names: `AddXDataIdempotencyStore`, `DataIdempotencyStore.PurgeExpiredAsync`.

## From plan F
- Accepted: CommitToken unmapped column (SQL Server ROWVERSION, PostgreSQL XID8 DEFAULT pg_current_xact_id()); global read = raw SQL through QueryRawAsync with DataRecordMetadata<T>.Read; SQL Server orders by CommitToken; MySQL/Oracle have no event-store scripts → global reads throw NotSupportedException; rowversion changes on UPDATE (only soft delete updates domain rows, filtered); SkipToDeadLetter retries maxAttempts (default 10) first; subscription tables in schema `Event` (documented); soft delete = tombstone insert then rows + snapshots marked DELETED in one transaction; snapshot EventVersion 1, changed memento shape → F4 full replay, memento names keep CacheTypeNames.Of; SQLite extended codes recognised from message with primary 19; PartitionKey (G1) and trace columns (H2) added by their own tasks in the same scripts.
- SPEC CHANGE E9: `DataFunctions.UtcNow()` on PostgreSQL is `now()` (timestamptz), not `now() at time zone 'utc'`; the README states PostgreSQL columns compared with it must be timestamptz (the event tables are).
- RECONCILE G.9: the `$retention` lease uses F's `EventSubscriptionRows.TryAcquireAsync/ReleaseAsync`; G's `RetentionLease` class is dropped.
- RECONCILE G.2/G.4: the outbox converter resolves name + version through F's `EventSerializer`/`EventTypeRegistry` (F.4/F.5); G's receiver goes through it.
- Health of faulted subscriptions: G8 (G.11) via `IEventSubscriptionStore.ListAsync`.

## Application rule
Before each workstream starts, the controller applies the CORRECTIONS / SPEC CHANGES / RECONCILE lines of this file that concern it to its plan (first commit of the workstream branch), and re-checks consumed names against what is merged.
