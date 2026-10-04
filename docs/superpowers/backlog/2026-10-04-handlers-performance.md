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
| Entering and leaving the ambient scope (`RequestScopeAccessor.BeginScope(...).Dispose()`) | 37 ns | **112 B** |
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
| H3 | Important | Every send enters the ambient scope when no one has: nothing in an ASP.NET Core application sets `RequestScopeAccessor.Current`, so every request pays it | `Mediator`, `PipelineServices.EnterScope` | 37 ns and all of the 112 B of a send |
| H4 | Moderate | The three behavior lists are resolved on every request, even when none is registered for the request type (fixed when the container is built) | `RequestPipelineCache` and the stream caches | 41 ns per send |
| H5 | Moderate | Every send runs two or three async state machines (`Mediator.SendAsync`, the pipeline lambda, `RunPreBehaviorsAsync` called even with no pre-behavior), even when the handler completes synchronously | `Mediator`, `RequestPipelineCache`, `PipelineServices.RunPreBehaviorsAsync` | most of the remaining ~57 ns |
| H6 | Moderate | `ExceptionBehavior` (void and response) keeps its state machine when no `IRequestHandlerException` is registered; the stream and paged variants already return `nextHandler()` directly in that case | `ExceptionBehavior.cs` | 66 ns and 208 B per send |
| H7 | Moderate | The behavior chain allocates a closure and a delegate per link, per request | `InvokeChain` (three caches) | ~100 B per behavior |
| H8 | Minor | The untyped send looks up the request type and checks the delegate type on every call | `Mediator.SendAsync<TResponse>`, `RequestFactory.Typed` | 14 ns (0 behaviors) |
| H9 | Minor | The caching behavior concatenates its key on every call, hit included | `CacheEntries.Key` | one string per call |

## Resolution plan

Ordered by gain, then risk. Each step is measured with the same benchmark before and after; none changes the public API
unless stated.

1. **Streams without a scope per item (H1).**
   - Replace the `ScopedAsyncEnumerable` iterator with a hand-written enumerator.
   - Fast path: when `RequestScopeAccessor.Current` is already the mediator's provider, `MoveNextAsync` passes the call
     straight through (no state machine, no write).
   - Otherwise, capture an `ExecutionContext` carrying the scope once, when the stream is created. Run each inner
     `MoveNextAsync` under it with `ExecutionContext.Run` and a static callback, which swaps the context without
     allocating.
   - Apply the same to `ScopedAsyncPagedEnumerable.ScopedEnumerator`.
   - Tests: the scope is ambient inside the handler's iterator at every step, also after an asynchronous step; it never
     leaks to the consumer.
   - Expected: about the handler's own cost plus a pass-through layer, 0 B per item.
2. **A pipeline shape computed once per request type (H2, H4).**
   - Add a singleton `PipelineShape` cache, registered by `AddXMediator` and injected into the scoped `Mediator`. Per
     request type it holds:
     - the number of behaviors, pre- and post-behaviors;
     - the order of the behaviors, computed once from their run-time types and `HandlerOptions`.
   - Registrations are fixed once the container is built, so both are stable for its lifetime.
   - Per request:
     - an empty kind is not resolved;
     - an ordered kind is reordered by the cached permutation, with no reflection and no copy beyond the array the
       chain needs.
   - Tests: ordering parity with `PipelineOrdering.Sort` for every combination the existing ordering tests cover; a
     factory registration that returns another type keeps working.
   - Expected: -41 ns without behaviors, -250 ns with three.
3. **The ambient scope opened once per HTTP request (H3).**
   - Add middleware to Xpandables.AspNetCore.Net that opens `RequestScopeAccessor.BeginScope(context.RequestServices)`
     around the request, and register it with the existing AspNetCore setup.
   - `Mediator` then finds its provider ambient and skips the write.
   - Document for hosted services and background work: open the scope once per unit of work.
   - Expected: -37 ns and -112 B per send inside an HTTP request; together with steps 2 and 5, 0 B for a send without
     behavior.
4. **ExceptionBehavior without a handler is a pass-through (H6).**
   - `if (exceptionHandler is null) return nextHandler();` in both request variants, as the stream variants already do.
   - Expected: -66 ns and -208 B.
5. **Synchronous fast path (H5).**
   - When no scope has to be entered (step 3) and the shape (step 2) has no pre-behavior, behavior or post-behavior,
     `SendAsync` returns the handler's `ValueTask` directly, with no state machine.
   - Otherwise only the needed parts are awaited, and `RunPreBehaviorsAsync` is not called for an empty list.
   - Expected: a send without behavior close to the 26 ns of resolving the handler.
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

| Scenario | Now | Expected |
|---|---|---|
| Send without behavior, inside an HTTP request | 161 ns, 112 B | ~30-40 ns, 0 B |
| Send with three behaviors | 521 ns, 600 B | ~150 ns, the chain's allocations only |
| Streams | 4.6x, 112 B per item | ~1.1x, 0 B per item |

Verification for every step:
- the benchmark, before and after;
- the System.Handlers, AspNetCore.Net and Events tests (the Events consumers read the ambient scope);
- the full Docker suite and the AOT probes;
- a final review of the whole branch.
