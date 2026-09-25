# System.Net (Xpandables.Net) review — design

Date: 2026-09-25 · Branch: `review/system-net` · Target version: **10.1.0** (System.Net + System.Generators)

## Goal

First library of the library-by-library modernization program. Make `Xpandables.Net` fully Native AOT
compliant (no `RequiresUnreferencedCode` / `RequiresDynamicCode` left), replace reflection with source
generation, remove code that duplicates the .NET 10 BCL or has no consumer, fix the correctness bugs found
during review, and remove internal duplication.

## Ground rules (agreed)

- Breaking changes to the public API are allowed. Each one is documented in `BREAKING-CHANGES.md`
  (Before/After, **Why**, **Migration**) and `MIGRATION.md`.
- A change is not held back because it breaks another library of the repo. The breakage is recorded in
  `docs/superpowers/pending-adjustments.md` (project, API, replacement) and fixed during that library's own
  review.
- "Green" means: `System.Net`, `System.Net.Tests`, `System.Generators`, `System.Generators.Tests` build in
  Release with zero warnings and all their tests pass. The solution-wide CI stays red until the pending
  adjustments are done.
- Channels / Dataflow: no genuine use case in this library; not introduced.

## Definition of done

1. `grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode" System.Net --include=*.cs` returns nothing.
2. A throwaway Native AOT console (scratchpad, references only System.Net + System.Generators) that exercises
   `Result`, `ElementCollection` (incl. JSON), `Optional`, `AddXServicesGenerated` and
   `AddXCacheTypesGenerated` publishes with zero IL warnings and exits 0.
3. Green (see above) after every commit.
4. `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `System.Net/README.md`, `System.Generators/README.md`,
   `System.Generators/AnalyzerReleases.Unshipped.md`, `docs/superpowers/pending-adjustments.md` updated.
5. Versions of System.Net and System.Generators set to 10.1.0.

## Lot 0 — Build

`GeneratePackageOnBuild` is `true` unconditionally in all 11 shipped `.csproj`, so a Debug build overwrites the
`.nupkg`. Remove it from every `.csproj` and set it once in `Directory.Build.props` (it is path-independent):
`<GeneratePackageOnBuild Condition="'$(Configuration)' == 'Release'">true</GeneratePackageOnBuild>`, only for
non-test projects (same exclusion pattern as `IsAotCompatible`, AotProbe excluded).

## Lot 1 — Correctness fixes (TDD: failing test first)

| # | Location | Fix | Regression test |
|---|---|---|---|
| 1 | `Results/ResultExtensions.cs` `Try(Action)` | Direct `try/catch` body (mirror `Try<TResult>`). `Try<T>(Action<T>,T)` then binds correctly | `Try(() => {})` succeeds; throwing action fails; no stack overflow |
| 2 | `Collections/ElementCollection.cs` `Equals` | Different counts → `false` | `{a}` != `{a,b}` |
| 3 | `Optionals/Optional.cs` `Value`, `GetValueOrDefault` ×2 | Test `_hasValue`, not `_value is T` | `Some<string?>(null)`: `HasValue` and `Value` consistent |
| 4 | `ThrowExceptionExtensions.cs` `Task` / `Task<T>` overloads | `async` + `await` inside `try`; existing tests awaited | Faulted task → `InvalidOperationException` |
| 5 | `TextGenerator.cs` | Re-save as UTF-8. The Windows-1252 bytes decode to the intended tail `,;!(-è_çàà)=@%µ£¨//?§/.?`, which is restored verbatim | `LookupCharacters` contains no `�` and ends with that tail |
| 6 | `States/StateContext.cs` | Validate + swap under lock; virtual callbacks and events raised after release; `CurrentState` getter lock-free (field is `volatile`) | Handler waiting on a transition started from another thread does not deadlock |
| 7 | `TextCryptography.cs` | `CryptographicOperations.FixedTimeEquals` in `AreEqual`; PBKDF2 iterations 100 000 → 600 000 | Round-trip + equality. Breaking: values encrypted with 100k iterations no longer decrypt |
| 8 | `Disposable.cs`, `DisposableAsync.cs` | `int` flag + `Interlocked.Exchange` | Two concurrent `Dispose` run disposal once |

`ConcurrentElementCollection` bugs, the shared mutable `ElementCollection.Empty` and the
`default(ElementCollection).Add` NRE are removed by the Lot 3 rewrite and covered by its tests.

## Lot 2 — Pruning and BCL

### Removed (with their tests)

- `ObjectExtensions.ChangeTypeNullable` (both) and its private `TryConvert*` / `LooksLikeJson` helpers; file
  deleted if empty.
- `DependencyInjection/StaticConfiguration.cs`; packages `Microsoft.Extensions.Configuration.Json`,
  `Microsoft.Extensions.Configuration.EnvironmentVariables`; `Microsoft.Extensions.Configuration` replaced by
  `Microsoft.Extensions.Configuration.Abstractions`.
- Package `Microsoft.Extensions.Caching.Abstractions` (unused).
- Open-generic decorators: `XTryDecorate<TService,TDecorator,TMarker>`, `XTryDecorate(Type,Type,Type)`,
  `DecorateOpenGenerics`, `TryMakeGenericType`, `GetGenericParameterTypeConstraints`. `Type`/`Func` overloads
  kept.
- `Collections/QueryableEmpty.cs` → `Array.Empty<T>().AsQueryable()`.
- `HttpStatusCodeExtensions.IsTooManyRequestsOfficial`.
- `ResultException` `ISerializable` constructor and `GetObjectData`.
- `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`,
  `NullableTimeOnlyJsonConverter` (System.Text.Json supports `DateOnly`/`TimeOnly` natively).
- `MemoryAwareCache`, `WeakCacheEntry` → `IMemoryCache` / `HybridCache` in MIGRATION.md.
- `MimeTypes` → `System.Net.Mime.MediaTypeNames` (constants) and ASP.NET Core
  `FileExtensionContentTypeProvider` (extension lookup) in MIGRATION.md.
- The 12 `StringExtensions.StringFormat` overloads → `string.Format`, interpolated strings,
  `string.Create(culture, $"...")`, `CompositeFormat` for hot reused templates.

The remaining `StringExtensions` members (`DeserializeAnonymousType`, `ToElementCollection`, `SplitTypeName`)
are checked for AOT safety; `DeserializeAnonymousType` is removed if it cannot be made AOT-safe.

### BCL replacements

- `TextGenerator.Generate` → `RandomNumberGenerator.GetString(lookupCharacters, length)`.
- All numeric `(HttpStatusCode)4xx/5xx` casts → named enum members.
- `ExceptionExtensions`: bare `catch` → `catch (JsonException)`, CA1031 suppression removed.
- `MimeTypes.GetExtension` disappears with `MimeTypes`.

### HTTP status ⇄ exception mapping

Invariant, tested over every defined 4xx and 5xx code: `code.GetException(msg).GetHttpStatusCode() == code`.

`GetException` (status → exception): a specific exception only where the meaning matches; otherwise
`new HttpRequestException(message, inner, statusCode)`, which carries the code.

| Status | Exception |
|---|---|
| 400 | `ArgumentException` |
| 401 | `AuthenticationException` |
| 403 | `UnauthorizedAccessException` |
| 404 | `KeyNotFoundException` |
| 405 | `NotSupportedException` |
| 408 | `TimeoutException` |
| 422 | `InvalidDataException` |
| 500 | `InvalidOperationException` |
| 501 | `NotImplementedException` |
| any other code | `HttpRequestException(message, inner, code)` |

`GetHttpStatusCode` (exception → status), first match wins:

1. `HttpRequestException { StatusCode: { } code }` → `code`
2. `ArgumentException` (incl. subclasses), `ValidationException`, `FormatException` → 400
3. `AuthenticationException` → 401
4. `UnauthorizedAccessException`, `SecurityException` → 403
5. `KeyNotFoundException`, `FileNotFoundException`, `DirectoryNotFoundException` → 404
6. `NotSupportedException` → 405
7. `TimeoutException` → 408
8. `InvalidDataException` → 422
9. `NotImplementedException` → 501
10. `OperationCanceledException` with a `TimeoutException` inner → 504; other `OperationCanceledException` → 499
    (non-standard "client closed request")
11. anything else (incl. `InvalidOperationException`, `IOException`, `SynchronizationLockException`,
    `InvalidProgramException`) → 500

Removed from the mapping: `WebException`, `DuplicateNameException`, `VersionNotFoundException`, `DataException`,
`InsufficientMemoryException`, `UriFormatException`, `StackOverflowException`, `OutOfMemoryException`.

## Lot 3 — AOT

### 3.1 `ServiceRegistrationGenerator` (System.Generators, new file)

Discovery — application-level:

- Current compilation: `SyntaxProvider` (classes with a base list) + semantic check.
- Referenced assemblies: `CompilationProvider`, walking only references that themselves reference
  `Xpandables.Net`, public types only.
- The discovery result is an equatable model (`ImmutableArray` of string-only records) so output is
  regenerated only when the model changes.
- Abstract types and open generic types are ignored.

| Family | Trigger | Emitted |
|---|---|---|
| Services | concrete class implementing `System.Composition.IAddService` | `AddXServicesGenerated(this IServiceCollection, IConfiguration)` calling `new T().AddServices(services, configuration)`; overload without configuration calling `AddServices(services)` |
| Web pipeline | concrete class implementing `Microsoft.AspNetCore.Builder.IUseService` — emitted only if that type exists in the compilation | `UseXServicesGenerated(this WebApplication)` and `UseXServicesGeneratedAsync(this WebApplication, CancellationToken)`; instances sorted by `Order` at run time |
| Cache types | `[CacheType]` / `[CacheType("name")]` (new attribute in System.Net) **or** concrete class implementing `System.Events.IEvent` (name = `[EventName]` constant argument, else `type.Name`) | `AddXCacheTypesGenerated(this IServiceCollection)` registering a singleton `ICacheTypeResolver` built from the name → type map |

Diagnostics (declared in `AnalyzerReleases.Unshipped.md`):

- `XSR001` warning — discovered service type has no accessible parameterless constructor; skipped.
- `XCT001` error — two types share a cache name; message names both.
- `XCT002` error — empty or whitespace cache name.

Distribution: consumers add the `Xpandables.Generators` package (documented in System.Net README), as for
Handlers. The generator is not embedded in the Xpandables.Net package.

### 3.2 `CacheTypeResolver`

- Instance-based and immutable: `public CacheTypeResolver(IReadOnlyDictionary<string, Type> types)`, stored as a
  `FrozenDictionary<string, Type>` (`StringComparer.Ordinal`). `Resolve` / `TryResolve` unchanged.
- Removed: all static state, the three `RegisterAssemblies` overloads, `s_assemblies`, `s_legacyPrefixes`.
- New `CacheTypeAttribute(string? name = null)` (class/struct targets, not inherited).
- `AddXCacheTypeResolver<TCacheTypeResolver>()` and `AddXCacheTypeResolver(Type)` (custom resolver
  implementations) are kept. The parameterless `AddXCacheTypeResolver()` is removed: the default resolver needs
  its name → type map, which only the generated `AddXCacheTypesGenerated()` (or a manual
  `new CacheTypeResolver(map)` registration) can supply.

### 3.3 MEF removal

- Removed: `IAddServiceExport`, `AddServiceExport`, `Composition/ExportCatalogs.cs` (`EmptyCatalog`,
  `RecursiveDirectoryCatalog`), `ExportOptions`, `ServiceExportExtensions`, `AddXServiceExports`, reflection-based
  `AddXServices`, package `System.ComponentModel.Composition`.
- Kept: `IAddService`, `AddService` (namespace `System.Composition` unchanged), `LazyResolved<T>`.

### 3.4 `ElementCollection` as a thread-safe sealed class

```csharp
public sealed class ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>
{
    private readonly Lock _lock = new();
    private readonly List<ElementEntry> _entries = [];
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
    private ElementEntry[]? _snapshot; // invalidated by every write
}
```

- Every read and write under `lock (_lock)`.
- Enumeration over a cached array snapshot (rebuilt after a write): no allocation for repeated reads, no
  "collection was modified" under concurrency.
- Kept: insertion order, case-insensitive keys, value merge on `Add`, collection expressions `[]`,
  `FromDictionary`, JSON converter + `ElementCollectionContext`.
- Removed: static `Empty` (shared mutable instance), implicit conversion to `ReadOnlyDictionary`
  (`ToReadOnlyDictionary()` remains), `ConcurrentElementCollection`.
- `Copy()` always returns a new instance. `+` / `-` operators return a new instance and never mutate operands.
- Equality: content-based and order-independent; hash = XOR of case-insensitive key hashes. Documented: a
  mutable collection must not be used as a dictionary key.

## Lot 4 — Deduplication and performance (behaviour-preserving unless stated)

Results:
- `Result.Merge(other)` → `Merge(other, MergeStrategy.Concat)`.
- `Result<T>.WithException/WithError/WithErrors` delegate to the `Result` versions.
- `Result.Equals(object)` delegates to `Equals(Result)`; `Result<T>.GetHashCode` → `HashCode.Combine`.
- Blanket `#pragma warning disable CS8604` → targeted `!` relying on `[MemberNotNullWhen]`.
- `ToResult(Exception)`: environment variable read once (`static readonly bool`).
- Shared private helper for `GetExtensions` / `GetErrors`.

Optionals:
- `GetEnumerator` → `yield` (no `List`, no boxed enumerator).
- `OptionalJsonConverter<T>` resolves `JsonTypeInfo<T>` once per converter instance.
- `IStructuralComparable.CompareTo(object?, IComparer)` uses the supplied comparer (contract fix).
- `implicit operator T(Optional<T>)` → `explicit` (breaking).
- `Optional` factory: `record struct` → `static class` (breaking).
- Comparison operators between `Optional<T>` and `T` removed (breaking); `IComparable` kept.
- `OptionalComparer.cs` renamed `Optional.Comparison.cs`.

Collections / JSON:
- `ElementEntryJsonConverter`: case-insensitive property-name comparison without `ToUpperInvariant()`.
- `ToDictionaryObject` / `ToDictionaryString`: single enumeration.
- `implicit operator string(ElementEntry)` removed (breaking) → `ToString()`.

Context / crypto:
- One internal `AsyncLocalScope<T>` replaces the two `RestoreScope` copies (`RequestScopeAccessor`,
  `CorrelationContextScopeExtensions`).
- `[StructLayout]` removed from `CorrelationContext`.
- `TextCryptography`: `Aes.EncryptCbc` / `DecryptCbc` one-shot APIs replace `MemoryStream` + `CryptoStream`.

Out of scope (YAGNI): benchmarks, extra `ResultJsonContext` primitives, Channels / Dataflow.

## Testing

| Lot | Tests |
|---|---|
| 1 | Strict TDD: failing test, then fix |
| 2 | Tests of removed APIs deleted; HTTP mapping round-trip test over all 4xx/5xx |
| 3 | `ElementCollection`: concurrency (`Parallel.For` Add + enumerate), `Copy` / `[]` isolation, order-independent equality. Generator: `CSharpGeneratorDriver` tests in System.Generators.Tests (same style as `HandlerSourceGeneratorTests`) asserting generated source and `XSR001` / `XCT001` / `XCT002`, including a referenced-assembly case |
| 4 | Existing tests stay green |

Every commit: `dotnet build System.Net -c Release` (0 warnings), `dotnet test System.Net.Tests`,
`dotnet test System.Generators.Tests`. End: Requires* grep, throwaway AOT probe, code-simplifier + C# review of
the full diff.

## Pending adjustments in other libraries (recorded, not done here)

- AspNetCore.Net: `UseXServiceExports*` → `UseXServicesGenerated*`; remove `IUseServiceExport`,
  `UseServiceExport`; doc mentions of removed JSON converters / contexts.
- System.Events: `AddXEventTypes(assemblies)` → `AddXCacheTypesGenerated()`; `CacheTypeResolver.RegisterAssemblies`
  references.
- System.Rests: `RestSettings.cs:225` doc (non-existent `System.MimeTypes` namespace); `GetHttpStatusCode`
  mapping changes (e.g. `IOException` now 500).
- Any consumer of `ElementCollection` as a struct (`default`, `Empty`, implicit conversion).
- AotProbe: stages depending on removed APIs.
