# System.Handlers: IMediator performance, findings and resolution plan

Measured with `System.Handlers.Benchmarks` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, one launch). Handlers
complete synchronously and return a cached response, so the numbers are the dispatch alone. Reports:
`.superpowers/sdd/handlers-benchmarks/baseline-*.md` and `anatomy-AnatomyBenchmarks.md`.

## Measurements

### One request in an existing scope (`SendBenchmarks`)

| Behaviors | Handler called directly | Handler resolved from the scope | `SendAsync<TRequest, TResponse>` | `SendAsync<TResponse>` (untyped) | `SendAsync<TRequest>` (void) |
|---|---|---|---|---|---|
| 0 | 1.6 ns | 22 ns | **161 ns, 112 B** | 175 ns, 112 B | 138 ns, 112 B |
| 1 | 1.7 ns | 23 ns | **213 ns, 320 B** | 259 ns, 320 B | 186 ns, 320 B |
| 3 | 1.8 ns | 26 ns | **521 ns, 600 B** | 636 ns, 600 B | 472 ns, 600 B |

### One request in its own scope, as an HTTP request runs (`ScopeBenchmarks`)

| | Time | Allocated |
|---|---|---|
| Scope + handler resolved + call | 101 ns | 408 B |
| Scope + `IMediator` resolved + `SendAsync` | **282 ns (2.8x)** | 552 B |

### Built-in behaviors (`BuiltInBehaviorBenchmarks`, ratio to a send without behavior, 157 ns, 112 B)

| | Time | Allocated |
|---|---|---|
| `ExceptionBehavior` with no exception handler registered | 223 ns (1.42x) | 320 B |
| One pre-behavior and one post-behavior | 244 ns (1.55x) | 112 B |

### Streams (`StreamBenchmarks`, ratio to the handler's sequence enumerated directly)

| Items | `CreateStreamAsync` | `CreateStreamPagedAsync` |
|---|---|---|
| 100 | **8.1 µs (5.1x), 12,112 B** | 8.3 µs (5.3x), 12,488 B |
| 10,000 | **746 µs (4.6x), 1,120,912 B** | 709 µs (4.4x), 1,121,288 B |

That is **112 B and about 58 ns per item**; the handler's own sequence allocates 208 B in all.

### Anatomy of a send (`AnatomyBenchmarks`)

| Part | Time | Allocated |
|---|---|---|
| Entering and leaving the ambient scope (`RequestScopeAccessor.BeginScope(...).Dispose()`) | 37-43 ns | **112 B** |
| Entering it inside an async method and letting the method restore the caller's context (one write, the scope object kept) | 31 ns | 72 B |
| Resolving the handler | 26 ns | 0 |
| Resolving the three empty behavior lists (behaviors, pre, post) | 41 ns | 0 |
| Resolving a list of three behaviors | 28 ns | 0 |
| Resolving `HandlerOptions` | 6 ns | 0 |

A send without behavior (161 ns) = scope 37 + handler 26 + lists 41 + about 57 ns of async state machines and calls.
With three behaviors, about 250 ns more come from ordering them on every request.

## Findings

| # | Severity | Finding | Where | Cost measured |
|---|---|---|---|---|
| H1 | Important | Every streamed item re-enters the ambient scope (two `AsyncLocal` writes) and goes through an extra async iterator | `ScopedAsyncEnumerable.Create`, `ScopedAsyncPagedEnumerable.ScopedEnumerator.MoveNextAsync` | 112 B and ~58 ns per item; 4.4-5.3x the handler's sequence |
| H2 | Important | The behaviors are ordered on every request: per behavior, the type name, `IsGenericType`, `GetGenericTypeDefinition` and a scan of the configured orders (ten defaults), and the resolved array is copied to be sorted | `RequestPipelineCache`, `StreamPipelineCache`, `StreamPagedPipelineCache`, `PipelineOrdering.Sort`, `PipelineServices.Resolve` | ~250 ns with 3 behaviors (521 ns against ~270 expected) |
| H3 | Important | Every send enters and leaves the ambient scope: two `AsyncLocal` writes and a scope object, although `SendAsync` is an async method, which restores the caller's context by itself; and the pipeline pays it even when nothing in it reads `RequestScopeAccessor.Current` | `Mediator`, `PipelineServices.EnterScope`, `AsyncLocalScope` | 37 ns and all of the 112 B of a send |
| H4 | Moderate | The three behavior lists are resolved on every request, even when none is registered for the request type (fixed when the container is built) | `RequestPipelineCache` and the stream caches | 41 ns per send |
| H5 | Moderate | Every send runs two or three async state machines (`Mediator.SendAsync`, the pipeline lambda, `RunPreBehaviorsAsync` called even with no pre-behavior), even when the handler completes synchronously | `Mediator`, `RequestPipelineCache`, `PipelineServices.RunPreBehaviorsAsync` | most of the remaining ~57 ns |
| H6 | Moderate | `ExceptionBehavior` (void and response) keeps its state machine when no `IRequestHandlerException` is registered; the stream and paged variants already return `nextHandler()` directly in that case | `ExceptionBehavior.cs` | 66 ns and 208 B per send |
| H7 | Moderate | The behavior chain allocates a closure and a delegate per link, per request | `InvokeChain` (three caches) | ~100 B per behavior |
| H8 | Minor | The untyped send looks up the request type and checks the delegate type on every call | `Mediator.SendAsync<TResponse>`, `RequestFactory.Typed` | 14 ns (0 behaviors) |
| H9 | Minor | The caching behavior concatenates its key on every call, hit included | `CacheEntries.Key` | one string per call |

## Resolution plan

Everything is done in System.Handlers: the mediator's performance must not depend on the host (ASP.NET Core, a worker, a
console or a test). The only change outside it is a small entry point in System.Net, which owns
`RequestScopeAccessor` and which System.Handlers already references. Steps are ordered by gain, then risk, and each
is measured with the same benchmark before and after. None changes the public API, except the new option of step 3
and the optional variant of step 6.

1. **A pipeline shape computed once per request type (H2, H4).**
   - Add a singleton `PipelineShape` cache, registered by `AddXMediator` and injected into the scoped `Mediator`. Per
     request type it holds:
     - the number of behaviors, pre- and post-behaviors;
     - the order of the behaviors, computed once from their run-time types and `HandlerOptions`.
   - Registrations are fixed once the container is built, so both are stable for its lifetime.
   - Per request:
     - an empty kind is not resolved;
     - an ordered kind is reordered by the cached permutation, with no reflection and no copy beyond the array the
       chain needs.
   - The same cache serves the stream and paged pipelines.
   - Tests:
     - ordering parity with `PipelineOrdering.Sort` for every combination the ordering tests cover;
     - a factory registration whose instance has another run-time type keeps its order;
     - one cache serves several containers without mixing them.
   - Expected: -41 ns without behaviors, about -250 ns with three.
2. **ExceptionBehavior without a handler is a pass-through (H6).**
   - `if (exceptionHandler is null) return nextHandler();` in both request variants, as the stream variants already do.
   - Expected: -66 ns and -208 B.
3. **The ambient scope at the cost of one write, or none (H3).**
   - **One write per send.**
     - `Mediator.SendAsync` is an async method, and an async method restores the caller's `ExecutionContext` when it
       returns, synchronously or not. So the scope is entered with a single write inside it, without a disposable
       object and without the restore write.
     - System.Net gets a non-disposable entry for that (for example an internal `RequestScopeAccessor.Enter`, visible
       to Xpandables.Handlers), documented as valid only inside an async method.
     - Measured: 43 ns / 112 B now; 31 ns / 72 B with one write and the scope object; about 40 B expected without the
       object.
     - In an application, other async-locals are set (`Activity`, logging scopes), and there the restore write also
       allocates, so the gain is larger.
   - **Already ambient.** As today, nothing is written when `RequestScopeAccessor.Current` is already the mediator's
     provider: a host or a caller that opens the scope once for a unit of work pays nothing per send. Nothing in
     System.Handlers relies on it.
   - **None when the application does not need it.**
     - New option `HandlerOptions.FlowRequestScope`, default `true`, the current behavior.
     - It is needed only for code in the pipeline that reads `RequestScopeAccessor.Current`, such as the Events
       consumers that run in a request scope. An application without such code sets it to `false`, and a send then
       writes nothing at all.
     - Owner decision: the default value.
   - Tests:
     - inside the handler, a behavior and a stream step, `RequestScopeAccessor.Current` is the mediator's provider;
     - after the send, synchronous or asynchronous, the caller's value is back;
     - with `FlowRequestScope = false`, nothing is written.
4. **Streams without the extra iterator and with at most one write per item (H1).**
   - Replace the `ScopedAsyncEnumerable` iterator, and `ScopedAsyncPagedEnumerable.ScopedEnumerator`, with a
     hand-written enumerator.
   - When the scope is ambient, or `FlowRequestScope` is `false`, `MoveNextAsync` passes the call straight through:
     no state machine, no write.
   - Otherwise one write per step, inside an async `MoveNextAsync` that restores the consumer's context (step 3's
     entry).
   - Not chosen: running each step under an `ExecutionContext` captured when the stream is created. It would be free
     per item, but the handler's iterator would then see the context of the creation instead of the consumer's
     (`Activity`, logging scopes, culture), which changes what the handler observes.
   - Expected:
     - 0 B and about 1.1x the handler's sequence when nothing has to be written;
     - about 40 B and roughly 2.5x per item (against 112 B and 4.6x) when every step enters the scope.
5. **Synchronous fast path (H5).**
   - When nothing has to be written (step 3: already ambient, or `FlowRequestScope` is `false`) and the shape
     (step 1) has no pre-behavior, behavior or post-behavior, `SendAsync` returns the handler's `ValueTask` directly,
     with no state machine.
   - Otherwise only the needed parts are awaited, and `RunPreBehaviorsAsync` is not called for an empty list.
6. **One invoker per chain (H7).**
   - Replace the per-link closures with one invoker object per request that holds the handler, the ordered behaviors,
     the request and the token, and creates the delegate of each link once: N + 1 allocations instead of 2N.
   - Behaviors that call `next` more than once (a retry) must keep working; the tests pin that.
   - Optional, a breaking change: a `next` that is a struct or receives the request, which removes the delegates. That
     is the owner's decision.
7. **Minors (H8, H9).**
   - Untyped send: cache the typed delegate per request type in the `RequestFactory` entry, so a lookup returns it
     without the type check.
   - Caching: keep the key as a value tuple of the request type and `CacheKey`. The boxing remains, but the
     concatenated string goes away. Or document the cost as accepted.

**Expected outcome** (to confirm by measurement):

| Scenario | Now | Expected, scope flowed (default) | Expected, scope already ambient or `FlowRequestScope = false` |
|---|---|---|---|
| Send without behavior | 161 ns, 112 B | ~75-85 ns, ~40 B | ~30-40 ns, 0 B |
| Send with three behaviors | 521 ns, 600 B | ~200-230 ns | ~170-200 ns, the chain's allocations only |
| Streams, per item | 4.6x, 112 B | ~2.5x, ~40 B | ~1.1x, 0 B |

Verification for every step:
- the benchmark, before and after;
- the System.Handlers tests and the Events tests (the Events consumers read the ambient scope);
- the full Docker suite and the AOT probes;
- a final review of the whole branch.

## Results (2026-10-04, final code, three launches per benchmark)

Reports: `.superpowers/sdd/handlers-benchmarks/final-*.md`.

| Scenario | Before | After |
|---|---|---|
| Send without behavior (typed / untyped / void) | 161 / 175 / 138 ns, 112 B | **76 / 99 / 67 ns, 72 B** |
| Send with one behavior | 213 ns, 320 B | **179 ns, 224 B** |
| Send with three behaviors | 521 ns, 600 B | **207 ns, 416 B** |
| A request in its own scope (as an HTTP request) | 282 ns (2.8x the handler), 552 B | **212 ns (1.9x), 520 B** |
| `ExceptionBehavior` without an exception handler | 223 ns, 320 B | **165 ns, 224 B** |
| One pre-behavior and one post-behavior | 244 ns | **159 ns** |
| Stream of 10,000 items (normal / paged) | 4.6x / 4.4x, 112 B per item | **3.0x / 2.8x, 72 B per item** |

The 72 B that remain on a send and on a stream step are the `AsyncLocal` write itself (the new execution context).
With `FlowRequestScope = false`, or when the caller already has the mediator's provider ambient, a send without
behavior allocates nothing, and a stream is the pipeline's sequence.

Decisions taken during the implementation:

- **Step 3: the entry is `RequestScopeAccessor.Exchange`.** It is internal to System.Net, visible to
  Xpandables.Handlers through `InternalsVisibleTo` (as planned). It sets the ambient provider and returns the
  previous one, without a scope object. On a synchronous completion the method builder ends the scope; on an
  asynchronous one a second write restores the previous value before the task completes, so a continuation that does
  not flow the execution context never runs in the scope.
- **H8 is kept as is.** `IRequestResolver` documents a call to `Resolve` at each untyped dispatch. The resolvers now
  hold the container's shapes, and the remaining gap with the typed dispatch (about 20 ns) is the type lookup that
  contract asks for.
- **H9 is accepted.** The cache key `"{request type full name}:{CacheKey}"` is documented, and applications remove
  entries by it, so the concatenation stays.
- **Failures go through the task.** Every failure of `SendAsync`, the container's included, is reported through the
  returned task, whether the scope is entered or not. A `try` block on the call costs nothing measurable there.
