# System.Net: performance against .NET alone, findings and resolution plan

Measured with `System.Net.Benchmarks` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, one launch). Each area of the
library is measured against the native .NET way of doing the same thing: `Result` against a record and a problem-details
class, `ElementCollection` against `Dictionary<string, StringValues>` (case-insensitive), `Optional<T>` against a nullable
reference, the ambient scopes against an `AsyncLocal<T>` set and restored, the state context against a field, a decorated
service against a hand-written factory, the memory-aware cache against `ConcurrentDictionary`, the MIME types against
`FileExtensionContentTypeProvider`, the status titles against `ReasonPhrases`, and `TextCryptography` against AES-256-GCM
with PBKDF2 written with .NET's primitives (the same work). Reports: `.superpowers/sdd/net-benchmarks/baseline-*.md`.

## Measurements

| Area | Process | .NET | System.Net | Ratio |
|---|---|---|---|---|
| Results | A success with a value | 5.9 ns, 32 B | 8.2 ns, 88 B | 1.38x |
| | A failure with a title and two errors | 61 ns, 328 B | 139 ns, 544 B | 2.28x |
| | Map a success | 7.5 ns, 32 B | 11.8 ns, 88 B | 1.58x |
| | Map a failure (two errors) | 6.6 ns, 32 B | 141 ns, 480 B | 21x |
| | An exception as a failure | 6.4 ns, 48 B | 17.4 ns, 88 B | 2.73x |
| | Problem details read from JSON | 717 ns, 1,216 B | 1,357 ns, 1,712 B | 1.89x |
| | JSON of a success | 174 ns, 168 B | 515 ns, 1,064 B | 2.96x |
| | JSON of a failure (two errors) | 199 ns, 184 B | 470 ns, 440 B | 2.36x |
| | Equals / GetHashCode / Merge of two failures | | 120 ns, 312 B / 34 ns / 319 ns, 576 B | |
| Collections | Build five entries | 105 ns, 464 B | 296 ns, 888 B | 2.82x |
| | A lookup | 4.9 ns | 16.3 ns | 3.35x |
| | An enumeration of five entries | 3.8 ns | 14.8 ns | 3.92x |
| | Copy six response headers | 174 ns, 544 B | 388 ns, 1,160 B | 2.23x |
| | JSON of five entries | 245 ns, 184 B | 383 ns, 392 B | 1.56x |
| Optionals | Bind | 0.38 ns | 0.31 ns | 0.79x |
| | Bind asynchronously (a completed task) | 8.6 ns | 23.7 ns, 152 B | 2.76x |
| | Enumerate a value | 0 ns | 10.0 ns, 40 B | |
| Scopes | A correlation scope | 54.5 ns, 104 B | 52.8 ns, 104 B | 0.97x |
| | A request-services scope | 41.2 ns, 72 B | 41.6 ns, 72 B | 1.01x |
| States | A transition | 4.1 ns | 36.9 ns | 9.1x |
| Decorators | Resolve a decorated transient | 24.4 ns, 48 B | 45.6 ns, 80 B | 1.87x |
| Cache | A hit | 5.0 ns | 3.3 ns | 0.67x |
| | Add or update | 17.1 ns | 160 ns, 112 B | 9.4x |
| Lookups | A MIME type from a path | 14.9 ns, 32 B | 8.1 ns | 0.54x |
| | A status title | 0.84 ns | 1.12 ns | 1.33x |
| Cryptography | Encrypt (PBKDF2 600,000 iterations, AES-GCM) | 121 ms, 544 B | 120 ms, 712 B | 0.99x |

## Findings

| # | Area | Finding | Measured cost |
|---|---|---|---|
| F1 | Result JSON | `Result` is serialized through its public properties: the getters of `Errors`, `Headers` and `Extensions` create the three collections (twelve objects) on the result being written, a side effect, and each is written even empty (`"errors":[],"headers":[],"extensions":[]`); `IsSuccess`, `IsInformational` and `IsFailure`, derived from `statusCode`, are written too (Result.cs:63-148, ResultJsonContext.cs:46-50) | success: 2.96x and 6.3x the bytes |
| F2 | Results | Converting a result to another type (`ToResult<T>`, a failed `Map` or `Bind`, System.Rests' `ToRestResponse<T>`) copies each collection with `ElementCollection.With(IEnumerable)`: unsized, the lock taken per entry, an enumerator boxed (Result.cs:169), although `ElementCollection.Copy()` copies pre-sized under one lock (ElementCollection.cs:540-552); `WithErrors`, `WithHeaders`, `WithExtensions` create the target collection even for an empty source, and callers passing another result's collections create those too (Result.cs:531, 562, 604; ResultExtensions.cs:116-118) | Map of a failure: 141 ns and 480 B |
| F3 | Results | `Merge` takes the lock twice per entry (`ContainsKey` then `Add`) and enumerates each collection through a boxed enumerator; `Equals` of two collections allocates a dictionary and compares values with LINQ `SequenceEqual` (boxing both `StringValues` and both enumerators, ElementCollection.cs:593-605); adding values to an existing key does the same `SequenceEqual` (:846) | Equals 120 ns and 312 B; Merge 319 ns and 576 B |
| F4 | Results (correctness) | `Map` of a success builds `Result.Success(mapped)`: the result's status (201, 202), location, headers and extensions are dropped (Result.cs:716-727) | (correctness) |
| F5 | Collections | Every collection is five objects (the collection, a `Lock`, a `List`, a `Dictionary` with case-insensitive keys, and an `ElementEntry` record per entry), grown from capacity 0; every read takes the lock (a lookup, `Count`, an enumeration's snapshot); `ToString()` joins values through a boxing `StringJoin` where `StringValues.ToString()` does it (:792) | build 2.82x and 1.9x the bytes; lookup 3.35x; enumeration 3.92x |
| F6 | Collections | `HttpHeaders.ToElementCollection()` (System.Rests' path and AspNetCore's) creates an unsized collection and a `string[]` for every header, a single value included (HttpHeadersExtensions.cs:46-55) | 2.23x and 2.1x the bytes |
| F7 | Collections JSON | The entry converter allocates a string per property name (`reader.GetString()`), a `List<string>` and an array per entry, and writes its property names as strings rather than `JsonEncodedText`; the collection converter reads into a list, then re-adds every entry under the lock (ElementCollectionJsonSerialization.cs:71-91, ElementEntryJsonSerialization.cs:76-141); `ElementCollectionContext`, `ElementEntryContext` and `OptionalJsonContext` write indented JSON | 1.56x and 2.1x the bytes |
| F8 | Results | Problem details are read from a `JsonDocument` built from the text (ResultExtensions.cs:363-371), where a reader pass over the UTF-8 bytes would do | 1.89x |
| F9 | Optionals | The asynchronous members return `Task` (an allocation even when the binder completes at once), and the Task-based extensions stack three async layers per call (OptionalAsync.cs:36-248, OptionalExtensions.cs:138-360); enumerating an optional that holds a value allocates an iterator (Optional.cs:100-106) | async bind 2.76x and 152 B; enumeration 40 B |
| F10 | States | A transition reads `DateTimeOffset.UtcNow` for its event arguments even when nothing subscribes to the transition events (StateContext.cs:89-94) | 9.1x (about 25 ns of 37) |
| F11 | Cache | `AddOrUpdate` allocates a closure and a delegate per call (`(_, __) => entry`, MemoryAwareCache.cs:153) and a new weak reference even when the key holds one already | 9.4x and 112 B |

Not findings: the correlation and request-services scopes cost what an `AsyncLocal<T>` set and restored costs (0.97x,
1.01x): the 0.26 µs the event-context middleware adds to an ASP.NET Core request is the price of an async-local value on
the rest of the request, which any ambient context pays. The MIME types and the cache hits are faster than .NET's own;
the status titles cost a switch. `TextCryptography` costs what AES-256-GCM and PBKDF2 at its 600,000 iterations cost (a
key derived per call, documented). A decorated service costs a keyed resolution of the inner one and its factory's
argument array (21 ns), what reaching the decorated registration requires. `Optional<T>.Bind` costs nothing.

## Resolution plan

Each step is measured with the benchmark that showed it and kept only if it gains. System.Net is a dependency of every
library: each step runs every dependent suite and the AOT probes.

### Decisions for the owner

- **D1 (F1): the JSON of a result.**
  - Errors, headers and extensions written only when they hold entries, and never created to be written: a converter
    for `Result` and `Result<T>` (reading as today), or JSON-only members, whichever stays source-generation and AOT
    safe for the application's own `JsonSerializerContext`.
  - `IsSuccess`, `IsInformational`, `IsFailure` not written (derived from `statusCode`; reading never needed them).
  - Recommended: both. Cost: the JSON shape of a result changes (no empty arrays, no derived flags).
- **D2 (F4): `Map` of a success keeps the result's status, title, detail, location, headers and extensions**, with the
  mapped value (`Bind` keeps the binder's result, which is the binder's choice). Recommended: yes.
- **D3 (F9): the asynchronous optional members return `ValueTask<Optional<T>>`**, and the extensions call them without
  intermediate async layers. Recommended: yes. Cost: the signatures change.

### Steps

1. **F2: a result converted or filled without creating what is empty.** Copies through `Copy()` (one lock, pre-sized);
   `WithErrors`, `WithHeaders`, `WithExtensions` add only a source that holds entries, and callers pass the source
   through its flags (AspNetCore's validator, `Exception.ToResult` of a `ResultException`). Tests: a failure converted
   keeps its errors, independent; an empty source creates nothing.
2. **F3: comparing and merging without dictionaries or boxing.** `Equals` compares each entry through the other
   collection's index; values compared with `StringValues.Equals`; `Merge` adds through one lock per collection.
   Tests: equality and hash of equal, reordered and different collections; merge strategies as before.
3. **F5: a collection cheaper to build and to read.** Pre-sized where the size is known; a struct enumerator over the
   snapshot (no enumerator allocation); `ToString()` through `StringValues.ToString()`; the lock kept (a collection is
   safe across threads, as its tests require). Tests: the cost of five entries, a lookup, an enumeration; concurrent
   additions as before.
4. **F6: response headers copied pre-sized, a single value without an array.** Tests: single and multiple values.
5. **F7: the collection's JSON read and written without intermediate copies**: property names compared as UTF-8 and
   written as `JsonEncodedText`, values read into an exact array, the collection built pre-sized; the library's contexts
   write compact JSON. Tests: the JSON round trip of entries with one and several values.
6. **D1** as decided. Tests: the JSON of a success, a failure with errors, a result with headers; reading them back.
7. **D2** as decided. Tests: a 201 with a location mapped keeps both.
8. **F8: problem details read in one pass of a reader over the UTF-8 bytes**, the extensions' raw values sliced from
   the bytes. Tests: the problem-details tests of `ResultCollectionTests` and `ResultExtensions` unchanged.
9. **D3 and the optional's enumerator (F9).** `ValueTask` members, the extensions without layers, a struct enumerator.
   Tests: the async members on a value and on empty; enumeration.
10. **F10: a transition reads the clock only when an event has subscribers.** Tests: the event arguments carry the time;
    the hooks run as before.
11. **F11: the cache updates an entry's weak reference in place**, without a closure. Tests: update, then hit; a
    collected value is a miss.
12. Final benchmark (three launches), results appended here.

Expected: a result's JSON at about 1.3x the record's; a failure mapped at a few tens of nanoseconds; a collection built
at about 1.8x and read at about 2x the dictionary (the lock remains); headers copied at about 1.4x; an asynchronous bind
without allocation; a transition at about 10 ns; a cache update at about 20 ns.

## Results

BenchmarkDotNet 0.15.8, three launches, .NET 10 in the SDK container. The JSON of a result is not measured: a result is not
serialized (D1).

| Area | Process | .NET | Before | After |
|---|---|---|---|---|
| Results | A success with a value | 8.1 ns, 32 B | 1.38x, 88 B | 1.27x, 88 B |
| | A failure with a title and two errors | 64 ns, 328 B | 2.28x, 544 B | 1.24x, 280 B |
| | Map a success (D2: the result's members kept) | 9.6 ns, 32 B | 1.58x, 88 B | 3.06x, 88 B |
| | Map a failure (two errors) | 5.6 ns, 32 B | 21x, 480 B | 8.2x, 200 B |
| | An exception as a failure | 6.0 ns, 48 B | 2.73x, 88 B | 2.46x, 88 B |
| | Problem details read from JSON | 903 ns, 1,216 B | 1.89x, 1,712 B | 1.10x, 520 B |
| | Equals / GetHashCode / Merge of two failures | | 120 ns, 312 B / 34 ns / 319 ns, 576 B | 37 ns, 0 B / 24 ns / 92 ns, 216 B |
| Collections | Build five entries | 144 ns, 464 B | 2.82x, 888 B | 2.43x, 376 B |
| | A lookup | 4.7 ns | 3.35x | 3.23x |
| | An enumeration of five entries | 5.1 ns | 3.92x | 0.82x |
| | Copy six response headers | 180 ns, 544 B | 2.23x, 1,160 B | 0.93x, 416 B |
| | JSON of five entries | 264 ns, 184 B | 1.56x, 392 B | 1.23x, 360 B |
| Optionals | Bind asynchronously (a completed task) | 7.9 ns | 2.76x, 152 B | 2.34x, 72 B (the benchmark's Task.FromResult; the library adds none) |
| | Enumerate a value | 0 ns | 10.0 ns, 40 B | 1.5 ns, 0 B |
| States | A transition without subscribers | 4.4 ns | 9.1x | 4.2x |
| Cache | Add or update | 17.8 ns | 9.4x, 112 B | 8.0x, 80 B (a weak reference per entry and the dictionary's node) |
| Unchanged | Correlation and request-services scopes, a cache hit, a MIME type, a status title, a decorated service, cryptography | | | 0.48x-1.04x; the decorated service 2.45x (a keyed resolution); cryptography the cost of PBKDF2 |

The time of a lookup and of a build stays above the dictionary's: the collection is safe across threads and keeps its
lock for writes and lookups (a ruling). `Map` of a success copies what the result carries (D2), which a bare record does
not. What the review found (twelve minors, none critical or important) is fixed, each defect with a test that failed
first: the problem-details buffer cleared and sized to the payload, invalid UTF-16 refused, the transition time read at
the start, an undefined merge strategy concatenating, ASCII-only name matching, a default enumerator enumerating nothing.

A consequence of D1 for applications: a Native AOT minimal API lists every result type its endpoints declare (`Result`,
`Result<string>`, `Result<int>`, `Result<T>`) on its own source-generated context, for the Request Delegate Generator;
the library provided `Result` and `Result<T>` for the common `T` before. The AOT web probe lists them.

