## v10.1.0 - Unreleased

### Xpandables.Net — System.Net review

- **Changed** packaging: `GeneratePackageOnBuild` is set once in `Directory.Build.props` and only for Release
  builds of non-test projects. A Debug build no longer overwrites the published `.nupkg` of the same version.
- **Changed** the version of Xpandables.Net and Xpandables.Generators to 10.1.0.
- **Fixed** `ResultExtensions.Try(Action)` and `Try<T>(Action<T>, T)`: they called themselves and crashed the
  process with a stack overflow. They now run the action and return a success or failure `Result`.
- **Fixed** `ElementCollection.Equals` returned `true` for two collections with different counts (`{a}` equalled
  `{a, b}`).
- **Fixed** `Optional<T>`: a `null` payload now produces an empty optional. `Optional.Some<string?>(null)` used to
  report a value while `Value` threw. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `ThrowInvalidOperationException(Task)` and `ThrowInvalidOperationException<T>(Task<T>)` returned the
  task unobserved, so a failure never became an `InvalidOperationException`. They now await it; the returned task
  is a new task, not the argument.
- **Fixed** `TextGenerator.cs` was saved as Windows-1252; the accented characters of `LookupCharacters` depended on
  the build machine's code page and became U+FFFD elsewhere. The file is UTF-8 now.
- **Fixed** `StateContext<TState>` ran validation, callbacks and events inside its lock, and `CurrentState` took
  the same lock, so a handler waiting on another thread that used the context deadlocked. No user code runs under
  a lock any more; the state is swapped atomically and `CurrentState` is a volatile read. A transition that loses a
  race now throws `InvalidOperationException` instead of overwriting the newer state.
- **Changed** `TextCryptography`: PBKDF2 iterations 100 000 → 600 000 and a constant-time `AreEqual`. Values
  encrypted by 10.0.x no longer decrypt. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `Disposable.Dispose()` and `DisposableAsync.DisposeAsync()`: two concurrent calls both ran the
  disposal. The first call now wins atomically; later calls return immediately.
- **Changed** `TextCryptography.EncryptInternal`/`DecryptInternal` to use the one-shot `Aes.EncryptCbc`/`DecryptCbc`
  APIs instead of `MemoryStream`/`CryptoStream`, with byte-identical output for valid input (pinned by a
  known-answer test). Derived key material is zeroed after use. `Decrypt` on an empty cipher text now throws
  `CryptographicException` instead of returning `""`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Removed** `ObjectExtensions.ChangeTypeNullable`: a reflection-based conversion engine
  (`RequiresUnreferencedCode`, `RequiresDynamicCode`) that could not be made Native AOT safe. Use the typed
  `Parse`/`TryParse` API of the target type instead. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Removed** `StaticConfiguration` and the package's dependency on `Microsoft.Extensions.Configuration`,
  `.Configuration.Json`, `.Configuration.EnvironmentVariables` and `.Caching.Abstractions`; only
  `Microsoft.Extensions.Configuration.Abstractions` remains. Inject `IConfiguration` from the host instead. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Removed** the open-generic `XTryDecorate<TService, TDecorator, TMarker>` / `XTryDecorate(Type, Type, Type)`
  overloads: `Type.MakeGenericType` at run time is not Native AOT compatible. Decorate each closed service type
  explicitly. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `HttpStatusCode` extensions to use named status codes throughout and dropped duplicated or obsolete
  members (`IsTooManyRequestsOfficial` — use `IsTooManyRequests`).
- **Removed** helpers that duplicate the BCL: `DateOnlyJsonConverter`/`TimeOnlyJsonConverter` (+ nullable
  variants), `DeserializeAnonymousType`, and `QueryableEmpty<T>`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `MimeTypes.TryGetMimeType(ReadOnlySpan<char>, out string?)`, an allocation-free lookup;
  `GetMimeType(string)` now delegates to it.
- **Fixed** `MimeTypes` matched extensions case-sensitively (`GetMimeType("photo.JPG")` returned `null`):
  `ToFrozenDictionary()` dropped the table's `OrdinalIgnoreCase` comparer. Lookups and `Mappings` are now
  case-insensitive. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** a `MemoryAwareCache<TKey, TValue>(cleanupInterval, maxAge, TimeProvider)` constructor: the cleanup timer
  and entry ages come from the `TimeProvider`. The existing constructor uses `TimeProvider.System`.
- **Fixed** `MemoryAwareCache.Dispose()`: two concurrent calls could both run the disposal. The first call now wins
  atomically; later calls return immediately.
- **Changed** random text generation to use `RandomNumberGenerator.GetString` instead of a hand-rolled loop.
- **Changed** `HttpStatusCode.GetException(message)` / `Exception.GetHttpStatusCode()` so every 4xx/5xx status
  code round-trips (`code.GetException(m).GetHttpStatusCode() == code`); unmapped codes now produce an
  `HttpRequestException` carrying the status code instead of a loosely related exception type. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `ElementCollection` from a `readonly record struct` to a thread-safe `sealed class`: it locks
  internally, enumerates an immutable snapshot, keeps insertion order, and has no static `Empty`. Removed
  `ConcurrentElementCollection` (folded into `ElementCollection`). See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `CacheTypeResolver` to take an immutable `IReadOnlyDictionary<string, Type>` map in its
  constructor instead of a process-wide static registry populated by assembly scanning; removed
  `CacheTypeResolver.RegisterAssemblies`. **Added** `CacheTypeAttribute` to mark a type for name-based
  resolution. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Removed** MEF service exports (`IAddServiceExport`, `AddServiceExport`, `[Export]`, `ExportOptions`,
  `RecursiveDirectoryCatalog`) and the reflection-based `AddXServices(assemblies)`, along with the
  `System.ComponentModel.Composition` package dependency. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `Xpandables.Generators`' `ServiceRegistrationGenerator`: discovers concrete `IAddService`
  implementations (and `IUseService` pipeline extensions) of the application and its referenced assemblies at
  compile time and emits `AddXServicesGenerated(configuration)` / `AddXServicesGenerated()` and
  `UseXServicesGenerated(WebApplication)` / `UseXServicesGeneratedAsync(...)`, with no reflection or assembly
  scanning at run time. A type that cannot be constructed reports warning `XSR001` and is skipped.
- **Added** generation of the cache type resolver registration: `services.AddXCacheTypesGenerated()` builds the
  name → type map from `[CacheType]`-marked types and concrete `System.Events.IEvent` implementations (named by
  `[EventName]`, else the type name) at compile time; two types sharing a name is build error `XCT001`.
- **Fixed** `Result.Merge`, equality and problem-details parsing: deduplicated the three near-identical
  implementations into one shared code path.
- **Changed** `Optional<T>`: no longer converts implicitly to `T` (use an explicit cast or `.Value`); `Optional`
  is now a static factory class instead of a record struct; the `(Optional<T>, T)` comparison operators were
  removed in favour of `CompareTo`; `IStructuralComparable.CompareTo(object, IComparer)` now honours the
  supplied comparer instead of ignoring it. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `ElementEntry`: no longer converts implicitly to `string` (call `.ToString()` or read `.Values`);
  its JSON reading and dictionary conversions were streamlined. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `OptionalJsonContext`: it never registered `OptionalJsonConverterFactory`, so serializing or
  deserializing with the source-generated `JsonTypeInfo<T>` directly (e.g. `OptionalJsonContext.Default.OptionalInt32`,
  the AOT-recommended pattern) fell back to `Optional<T>`'s `IEnumerable<T>` collection shape (`[7]` instead of
  `7`) and threw `NotSupportedException` on read. The context now lists the factory in its
  `[JsonSourceGenerationOptions(Converters = ...)]`, so it round-trips on its own, without a hand-built
  `JsonSerializerOptions`.
- **Fixed** `OptionalJsonConverterFactory` threw `InvalidOperationException` ("JsonSerializerOptions instances
  cannot be modified once encapsulated…") when declared in a user `[JsonSourceGenerationOptions(Converters = ...)]`
  context: it added `OptionalJsonContext` to the already locked `TypeInfoResolverChain`. The factory no longer
  touches the options; `OptionalJsonConverter<T>` takes the value's metadata from the caller's options and falls
  back to `OptionalJsonContext` for the primitive types it declares.
- **Fixed** `ElementEntryContext.Default.ElementEntry` and `ElementCollectionContext.Default.ElementEntry` threw
  `NotSupportedException` on every read (the generated metadata cannot instantiate `StringValues`).
  `ElementEntry` now carries `[JsonConverter(typeof(ElementEntryJsonConverter))]`, so every context and options
  instance uses the hand-written converter. `ElementEntryJsonConverterFactory` no longer adds `ElementEntryContext`
  to the options' locked `TypeInfoResolverChain` (which threw `InvalidOperationException` from a source-generated
  context). An entry with no string value (`{"key":"a","values":[]}`) now throws `JsonException` instead of
  `ArgumentOutOfRangeException`. `ElementEntryJsonConverter` now always writes `values` as an array — a
  single-value entry is `["v"]`, no longer `"v"`; the reader accepts both. `ElementCollection`'s JSON output is
  unchanged. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `ResultExtensions.ToResult(Exception)` treated a process with neither `DOTNET_ENVIRONMENT` nor
  `ASPNETCORE_ENVIRONMENT` set as Development and put `exception.Message` into the `Title` returned to HTTP
  clients. An unset environment is now Production, as in ASP.NET Core, and the name is compared
  case-insensitively. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `ThrowInvalidOperationException` (`Func<T>`, `Task`, `Task<T>`) wrapped `OperationCanceledException`
  in `InvalidOperationException`, so a cancelled operation looked like a failure. Cancellation now propagates
  unwrapped. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `ElementCollectionJsonConverter` read the items of a nested array inside the collection's array as
  entries and stopped at its closing bracket, leaving the reader out of step (`JsonException`: "read too much or
  not enough"). Array items that are not entry objects are now skipped whole.

### Xpandables.Net — generators re-review

- **Changed** Xpandables.Net depends on Xpandables.Generators and flows it: service registration, cache types and
  `Optional<T>` JSON converters are generated in every project that references it.
- **Added** `OptionalJsonConverters` (`Register<T>()`), filled by the new `OptionalJsonConverterGenerator`; warning
  `XOJ001` reports an `Optional<T>` whose `T` generated code cannot reach.
- **Removed** the reflection fallback of `OptionalJsonConverterFactory` (`MakeGenericType`, `Activator.CreateInstance`)
  and its AOT-warning suppression: an unregistered `T` throws `NotSupportedException`.
- **Changed** `DefaultJsonSerializerContext` throws when its options have no `TypeInfoResolver`.
- **Changed** (Xpandables.Generators) the service and cache-type entry points are emitted in a library only when it
  declares something to register (always in an application), so a library and its `InternalsVisibleTo` test project no
  longer produce an ambiguous `AddXServicesGenerated` call.
- **Fixed** README samples: `AddXLazyResolved` (an AspNetCore.Net method), extending `ResultJsonContext` across
  assemblies, and the manual generator install.

### Xpandables.Generators — generator warnings honour `#pragma`

- **Fixed** a warning of a source generator (XHG…, XEC…, XOJ…, XVA…, the data and REST generators) could not be
  suppressed by `#pragma warning disable`: its location was re-created from the file path, outside every syntax tree.
  It is now reported in the document's syntax tree (kept by reference, so incremental caching is unchanged); NoWarn and
  `.editorconfig` worked and still do.

### Xpandables.Validations — System.Validations review

- **Changed** version 10.1.0; flows Xpandables.Generators; no reflection (assembly scanning and
  `Validator.TryValidateObject` removed).
- **Added** (Xpandables.Generators) `ValidatorGenerator`: an attribute validator per validated type with the semantics
  of `TryValidateObject` (checked against it by a parity test), and `AddX{Assembly}Validators()`; diagnostics `XVA001`
  (not accessible / no public constructor), `XVA002` (generic), `XVA003` (attribute cannot be rebuilt).
- **Added** `GeneratedValidation` (for the generated code), `AddXCompositeValidator<T>()`,
  the `GetRequiredValidator(Type)` extension of `IValidatorProvider` (`ValidatorProviderExtensions`).
- **Changed** one lookup layer: `IValidatorProvider` over a frozen resolver map (the factory layer is removed;
  `ValidatorProvider` is internal); every validator registered for a type runs (archive 808dba44).
- **Fixed** an `IRequiresValidation` type without validator validated as successful (archive 808dba44); validators
  resolved and released in the caller's scope, registrations idempotent (archive 67fc207f); `Specification<T>` compiled
  once, coherent equality, null operands rejected, `IEnumerable` extensions no longer ambiguous with a specification.
- **Removed** `IValidatorFactory`, `ValidatorFactory`, `AddXValidatorFactory*`, `DefaultValidator<T>`,
  `AddXValidators(assemblies)`, `AddXCompositeValidator()`, `Validator<T>.ServiceProvider` and its constructor;
  `IValiadatorExtensions` renamed `ValidatorServiceCollectionExtensions`.

### Xpandables.Handlers and Xpandables.Net — `[Obsolete]` members removed

- **Removed** the untyped `IRequestProvider` lookups (`Delegate? TryGetHandler(Type)` and the three generic forms);
  the typed lookups are abstract.
- **Removed** the `MultipleValidationException` legacy serialization constructor and `GetObjectData` override.
- **Added** a test per assembly that fails on any `[Obsolete]` member.

### Xpandables.Events — deferred minors

- **Fixed** a failing rollback after a failed append replaced the append's failure: the original exception is rethrown
  and the rollback's is logged.
- **Changed** under a snapshot (SQL Server SNAPSHOT, PostgreSQL REPEATABLE READ or SERIALIZABLE), an append that lost
  the race throws `EventStreamConcurrencyException` (SQL Server's 2601 or 3960, read from the exception's `Data` as
  SqlClient writes it), also when SQL Server rolled the transaction back, and the inbox reports `PROCESSING`;
  `ActualVersion` is `long?`; outside a snapshot the re-read decides, so a duplicate event id is no longer a concurrency
  conflict. Tested against SQL Server 2022 and PostgreSQL. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `AddXEventConsumer` registers a consumer once; with a factory, it replaces the consumer's earlier
  registration (the generated one included). See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** the docs: the generated consumer registration needs `using System.Events.Generated;`; BREAKING-CHANGES says
  that the generated registration also takes non-sealed consumers (the scan took sealed ones only).

### Xpandables.Handlers — deferred minors

- **Changed** `AddXPipelineBehavior`, `AddXPipelinePreBehavior`, `AddXPipelinePostBehavior`,
  `AddXStreamPipelineBehavior`, `AddXStreamPagedPipelineBehavior`, `AddXStreamPipelinePostBehavior` and
  `AddXStreamPagedPipelinePostBehavior` register with `TryAddEnumerable`: a second registration of the same behavior, or a second call of the
  generated `AddX{Assembly}Handlers`, adds nothing (the behavior ran twice per request). See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** the request pipelines run their pre-behaviors through the same helper as the stream pipelines.
- **Fixed** the docs of the paged authorization check: a denied, cancelled or failed attempt is evaluated again on the
  next use of the sequence; the generated `AddX{Assembly}Handlers` says that a second call registers nothing more.

### Xpandables.Net — deferred minors

- **Changed** `OptionalJsonConverters.Register<T>()` is visible in IntelliSense: it is the documented fix for an
  `Optional<T>` your code never names closed (`Page<T>.Item` serialized as `Page<Money>`) and for a `T` reported as
  `XOJ001`. Registering a type twice has no effect (the docs said "the first wins", which nothing could observe).
- **Fixed** the `NotSupportedException` of an unregistered `Optional<T>` named generic types as ``List`1``; it writes
  `List<Money>`, `List<Money>[]`, `Money?` and `Outer<Int32>.Inner`.
- **Changed** `IStructuralComparable.CompareTo(null, comparer)` on an `Optional<T>` treats `null` as an empty optional,
  as `CompareTo(T?)` does (a value sorts after it; it returned -1), and `IStructuralEquatable.Equals` holds two empty
  optionals equal (it returned `false`, unlike `CompareTo` and record equality).
- **Changed** `TextCryptography.AreEqual` returns `false` for a default `EncryptedValue` without deriving a key.
- **Changed** the 24 asynchronous public methods (`Optional<T>.MapAsync`/`BindAsync`/`EmptyAsync`, the
  `Task<Optional<T>>` extensions, `FirstOrEmptyAsync`, `TryAsync`) throw `ArgumentNullException` at the call; a null
  argument faulted the returned task. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** enumerating an empty `Optional<T>` allocates nothing (the shared empty enumerator).
- **Fixed** the docs: `ResultJsonContext` no longer suggests extending it from another assembly (a partial class cannot
  span assemblies; chain your own context); `StateContext<TState>` names the previous state's exit among the callbacks a
  losing transition may already have run, and the reference comparison's blind spot (a state replaced then restored);
  `Disposable` and `DisposableAsync` say that a disposal that threw is not attempted again.
- **Changed** the four `Try`/`TryAsync` overloads suppress CA1031 explicitly instead of through an exception filter that
  was always true, and `GenerateSalt` catches `CryptographicException` directly; `ElementCollection.Equals` returns early for two empty collections; indentation is tabs throughout
  the library and its tests.
- **Added** tests: a refused state transition runs nothing, `AreEqual` with another length or a default value,
  disposal overlapping its concurrent calls (no timing), a disposal that threw, enumeration overlapping concurrent adds,
  two collections merging into each other, `AsyncLocalScope` across awaits and concurrent flows, the empty-optional
  comparison arms, the explicit-only unwrap.

### Xpandables.Generators — deferred minors

- **Added** `XGN001` (warning): a referenced assembly whose name maps to the same identifier (`My.App`, `MyApp`)
  already declares the generated `{Assembly}HandlerRegistrations`, `{Assembly}EventConsumerRegistrations` or
  `{Assembly}ValidatorRegistrations` class. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `UseXServicesGeneratedAsync` throws `ArgumentNullException` before returning its task and observes the
  token between services. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `XSR001`, `XSR002`, `XHG001`, `XEC001` and `XVA001` name why a type is not registered; `XSR001` said
  "no accessible parameterless constructor" for an `[Obsolete]` type. A service, route, handler or event consumer
  nested in a generic type is reported (it was skipped silently). `XHG001` and `XEC001` are retitled "… cannot be
  referenced by generated code".
- **Fixed** generated code that did not compile, or not under warnings as errors:
  - a service, route, handler, behavior, event consumer, event, validator or validated type marked `[Obsolete]`
    (warning form, `DiagnosticId` included) or `[Experimental]` — on the type, a containing type, a type argument or its
    assembly — is registered with the ids it raises suppressed in the generated file; the error form (CS0619, which no
    pragma suppresses) is reported and not registered; services and routes keep their earlier rule: `[Obsolete]` ones
    are reported and not registered;
  - an open behavior named by a keyword (`@struct<,>`), and a class marked for the compiled-query overloads named by
    one (`@class`, in `App.@event`), were written unescaped;
  - open behaviors and event consumers were closed over arguments their constraints reject: `int?` for `struct`, a
    nullable type for `notnull`, a non-nullable `class` or a non-nullable type constraint, a managed struct for
    `unmanaged`, a type with required members for `new()`.
- **Fixed** an open event consumer constrained on the event (`IEquatable<TEvent>`, `IBox<TEvent[]>`,
  `Holder.IMark<TEvent>`) matched no event.
- **Changed** every generated file uses CRLF line endings, whatever the build machine; the Optional converter
  registration file is an implementation output (built at compile time only, its diagnostics still live in the IDE);
  the paged-operator diagnostics are reported in the source tree.
- **Changed** the service-registration generator looks the contract types up once per compilation, checks a referenced
  type's accessibility once, and keeps a value-equal per-declaration model (it was recomputed on every edit); the
  paged-operator generator and the `XGN001` check observe cancellation.
- **Added** tests: exact generated sets, caching of the paged-operator plan, the service, data-repository and
  compiled-query steps and the event consumers, type shapes, run-time argument validation.

### Xpandables.AsyncPaged — deferred minors

- **Changed** a sequence made without a pagination factory (`AsyncPagedEnumerable.Create(source)`,
  `source.ToAsyncPagedEnumerable()`) reports its total only: `PageSize` and `CurrentPage` are 0. It reported one page
  as large as the sequence. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** disposing a paged operator's result disposes its paged source only, no longer the operator's own
  iterator, which belongs to its enumerator. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** every paged enumeration threw `OverflowException` after `int.MaxValue` items (the enumerator's item
  index, and the windowed minimum and maximum's, are `long`; the reported page saturates at `int.MaxValue`).
- **Fixed** the synchronous `Dispose` of a factory sequence never released an inner sequence that is only
  `IAsyncDisposable`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** the `ObjectDisposedException` of a disposed factory sequence named the private nested type instead of
  `AsyncPagedFactoryEnumerable<T>`.
- **Fixed** the `NotSupportedException` of an asynchronous `ThenByDescending` key over an unordered implementation
  named `ThenBy`.
- **Fixed** the XML docs: a pagination or sequence factory runs again after a failed attempt (once per successful
  attempt); the default strategy of the factory overload is `Manual`; a synchronous `Dispose` with nothing in
  flight releases inline and can throw; a later synchronous `Dispose` does not wait for a pending disposal.
- **Added** tests for cancellation honoured during disposal, a joiner observing a failed release, forced overlap of
  concurrent pagination callers, the remaining `SelectMany` shapes with a `null` inner collection, concurrent first
  use of a factory sequence, and disposal of an operator result while it is being enumerated.
- **Changed** no csproj carries a UTF-8 BOM any more, and `.editorconfig` keeps project files without one.

### Xpandables.AspNetCore.Mvc — review

- **Fixed** an invalid model with a model-level error was answered 500: `ModelState.ToResult()` threw on the empty key;
  model-level errors are kept under `$`, and come back under the empty key in `ToModelStateDictionary()`.
- **Fixed** a model error without a message (a binding exception) or with a blank one vanished from the problem details:
  it gets MVC's text, "The input was not valid.".
- **Changed** `[ApiController]`'s invalid-model response is the same `Result` problem details as every other failure,
  whatever the registration order; MVC failures carry a `traceId`, go through `CustomizeProblemDetails`, and a
  validation failure is MVC's `ValidationProblemDetails` (XML clients get XML).
- **Changed** `ControllerResultValidationFilterAttribute` is no longer registered globally: apply it where wanted.
- **Changed** content negotiation (`RespectBrowserAcceptHeader`, `ReturnHttpNotAcceptable`) is left to the application.
- **Fixed** `AddXControllerResultMvcOptions()` called twice added each filter twice.
- **Added** a public API snapshot and the no-`[Obsolete]` guard to AspNetCore.Mvc.Tests.

### AotProbe — Data and handler-behavior probes

- **Added** the `handler-behaviors` stage: `int` request, stream and paged stream through the built-in exception,
  authorization and caching behaviors, registered with the closed overloads and with the generated
  `AddXAotProbeHandlers(HandlerBehaviors…)`.
- **Added** the `data-sqlite` stage: Xpandables.Data on SQLite under Native AOT — `AddXData`, a `[DataRecord]` insert,
  query, constructor projection and stale `[ConcurrencyCheck]` update (`DBConcurrencyException`), SQL built and run
  with `decimal` predicates and selectors, a bound compiled query and a joined-entity filter, a joined transaction
  with a savepoint and a rollback-only participant, and the `Xpandables.Data` spans and durations. AotProbe publishes
  with 0 trim, AOT and generator warnings and runs both stages.

### Xpandables.EntityFramework — review

- **Changed** version 10.1.0; `Remove()` soft-deletes an `IEntity` whose hierarchy root maps `DeletedOn` (only
  `DeletedOn` is written, dependents untouched, the entity detached once saved); the named query filter
  `SoftDeleteQueryFilter.Name` hides soft-deleted rows; `EntityUnitOfWork` saves the context directly (its own
  transaction and execution-strategy wrapper are gone).
- **Fixed** `UpdatedOn` / `DeletedOn` were not set for an entity attached with `Update()` or removed without being
  loaded; a pooled context lost its timestamp handlers on its next lease.
- **Fixed** a commit failure retried by the execution strategy saved nothing (the unit of work's own transaction
  accepted the changes before committing).
- **Fixed** `DbUpdateConcurrencyException` was hidden behind `InvalidOperationException`.
- **Fixed** `GetRepository<T>()` ignored a registered class and could not build one with only a parameterless
  constructor; its error mentioned a nonexistent "InjectAmbientContext".
- **Added** `SoftDeleteQueryFilter`; the System.EntityFramework.Tests project (SQLite in memory), with a public API
  snapshot and the no-`[Obsolete]` guard.

### Xpandables.AspNetCore.Net — A2, Xpandables.AspNetCore.AsyncPaged 10.1.0

- **Fixed** an exception handled by `UseExceptionHandler` was answered 500: `ResultProblemDetailsService` counted the
  handler's bare `Status` as populated details; it now maps the exception (unwrapping `TargetInvocationException`,
  binding errors included) through the one mapping the middleware uses, with the registered status texts. A status
  the application chose (`StatusCodeSelector`, `IExceptionHandler`) is kept.
- **Fixed** a validation failure's status and title could come from different validators.
- **Fixed** a client reset (`IOException` on an aborted request) was logged as unhandled and answered.
- **Changed** a binding error is keyed by the parameter name, not "type name".
- **Fixed** `ResultMiddleware` and `ResultEndpointFilter` could not be resolved without `AddXResultProblemDetails()`;
  `ToProblemDetails` threw without an `IWebHostEnvironment`.
- **Fixed** every `OperationCanceledException` escaped the middleware: one the request did not cause is answered 504
  (timeout) or 500; an aborted request is still not answered.
- **Fixed** `BadHttpRequestException` messages were sent to clients outside development.
- **Fixed** a validator's 403/404 was hidden by an earlier validator's 400.
- **Fixed** (Xpandables.Net) a validation error that names no member was dropped; it is kept under `$`
  (`ValidationResultExtensions.ObjectLevelKey`).
- **Changed** (Xpandables.Net) `Exception.ToResult` reads no environment variable; the message reaches the title only
  through `reason`.
- **Fixed** `ResultHeaderWriter` let non-ASCII and control characters through (Kestrel threw), wrote `Location`
  unescaped, and echoed the request `Host` in a `WWW-Authenticate` realm (removed: the challenge is the authentication
  handler's).
- **Fixed** `EventContextMiddleware` subscribed to option changes on every request and copied unbounded headers into
  the events (100-character columns, so every append failed); `EventContextOptions` could not be configured.
- **Changed** `WithXResultSupport()` describes the value of a `Result<T>` in the endpoint metadata (OpenAPI), keeping
  a declared non-JSON type and the description; a string is sent as `text/plain; charset=utf-8`.
- **Fixed** a header name that is not an RFC 9110 token made Kestrel throw; it is dropped.
- **Changed** Xpandables.AspNetCore.AsyncPaged 10.1.0: a late failure aborts the connection instead of ending a
  truncated page; a non-request cancellation before the response starts is answered 500; docs corrected (no
  pagination headers; the serializer context is required; the Native AOT return-type metadata).
- **Changed** AotProbe.Web publishes a paged endpoint and checks the unwrapped response metadata; the probes no longer
  pack on Release builds (Native AOT refuses `GeneratePackageOnBuild`).

### Xpandables.AspNetCore.Net — A1

- **Changed** version 10.1.0; builds on the 10.1.0 libraries and flows Xpandables.Generators; no reflection and no
  `Requires*` annotation left; AotProbe has an `aspnetcore` stage, and the new AotProbe.Web (a minimal API app) is
  published Native AOT and run by CI.
- **Added** (Xpandables.Generators) `AddXMinimalEndpointRoutesGenerated()`: the application's `IMinimalEndpointRoute`
  implementations, with constructor injection.
- **Added** `HandlerBehaviors.Validation` and `HandlerBehaviors.DataUnitOfWork` (Xpandables.Handlers): the generated
  `AddX{Assembly}Handlers` closes `ValidationBehavior` and `DataUnitOfWorkBehavior` for the requests that implement
  `IRequiresValidation` / `IRequiresDataUnitOfWork`; `AddXValidationBehavior<TRequest, TResponse>()` and
  `AddXDataUnitOfWorkBehavior<TRequest, TResponse>()`.
- **Added** `HttpContextPrincipalAccessor` and `AuthorizationServicePolicyEvaluator`, with
  `AddXHttpContextPrincipalAccessor()` and `AddXAuthorizationPolicyEvaluator()`, for the Xpandables.Handlers
  authorization behavior.
- **Added** (Xpandables.Validations) `AddXValidator<TArgument, TValidator>()`: a validator the endpoint validator finds by
  type, without the assembly-scanning `AddXValidators`.
- **Changed** `AddXJsonSerializerOptions` adds the library's JSON metadata and registers `IJsonSerializerContext`;
  `AddXResultHeaderWriter()` and `AddXResultEndpointValidator()` keep earlier registrations.
- **Fixed** (archived work ported) one failure writer for the middleware, the filter and the validator; the validator's
  outcome independent of filter order, a failure without member errors stopping the endpoint, a missing validator
  failing loudly; validation problem details without MVC (4xx under Native AOT); declared content types only; exception
  messages in Development only; a failed `Result` rolled back by the unit of work, a commit failure kept.
- **Removed** MEF exports (`UseXServiceExports*`, `IUseServiceExport`, `UseServiceExport`), assembly scanning
  (`UseXServices(assemblies)`, `AddXMinimalEndpointRoutes(assemblies)`), `IMinimalEndpointRoute.AddServices` /
  `UseServices`, `Get…JsonSerializerOptionsOrDefault`; (Xpandables.Generators) the `[Obsolete]` generated forwarders
  `AddXHandlersGenerated()` and `AddMediator()`.
- **Changed** CI: the AOT gate fails on every trim (IL2xxx), AOT (IL3xxx) and Xpandables generator warning.
- **Added** (final review) the validation behavior for void, stream and paged requests and the unit-of-work behavior
  for void requests, with their closed registrations; the web host's generated `AddX{Host}Handlers` closes them for the
  marked requests of referenced libraries; warning `XHG004` for a marker no behavior serves; warning `XSR002` for a route
  that cannot be registered.
- **Fixed** (final review) validators resolved from the request scope (the factory was a singleton holding the root
  provider); every registered validator runs, and a validated request without a validator fails loudly in the behavior
  too; `Result<string>` sent as text, not mislabelled JSON; the validation behaviors annotated for Native AOT (IL2091);
  generated routes registered once; `AddXAuthorizationPolicyEvaluator` adds the authorization services.

### Xpandables.AspNetCore.Mvc (new)

- **Added** the package: the MVC integration moved out of Xpandables.AspNetCore.Net (same namespaces), not Native AOT
  compatible.
- **Fixed** (archived work ported) endpoint routing left on; a failure written as problem details with its status; a
  success without a value written as its status alone; no header writer cached per filter instance.
- **Changed** the registration class is `ControllerResultServiceCollectionExtensions` (`MvcServiceCollectionExtensions`
  collided with ASP.NET Core MVC's).

### Xpandables.Rests — R2

- **Fixed** paged JSON (Xpandables.AsyncPaged): one parser reads the items and the pagination (archive 99f1a3e3), so asking for the pagination first or mid-enumeration no longer loses items; a root array needs `topLevelValues`.
- **Fixed** a 2xx with an unreadable result is 502, not a success without a value; a 204 or empty body has no value on every request kind.
- **Fixed** PATCH writes values of any type and sends `application/json-patch+json`.
- **Fixed** custom factories and attribute providers are no longer shadowed by `AddXRestClient*`; every overload registers the defaults.
- **Fixed** an interceptor abort is 499 and stops the pipeline; Polly attempt timeouts and open circuits are 504 and 503; `Retry-After` is honoured.
- **Fixed** content headers given through `IRestHeader` reach the body (and no longer fail the send without one); `Accept` lists and content types with parameters are sent; cookie values are encoded; `ToRestResponseValidated` takes the response over.
- **Changed** (performance) every response streams from the transport; results deserialize from the body bytes; JSON bodies are UTF-8 bytes; body logging reads only what it logs; built requests without factories and generated requests reuse one immutable attribute; composers and interceptors are ordered without LINQ; response headers are copied without parsing (Xpandables.Net).
- **Removed** `DataFormat`, the `RestSettings.ContentType` duplicates of `MediaTypeNames`, `RestLogLevel`, the deserializers' `ResultType`, `RestResponseContext.IsAborted`; builder parameters are `path`; URI helpers are `RestUriExtensions`; every suppression is justified.

### Xpandables.Rests — R1

- **Changed** version 10.1.0; builds on the 10.1.0 libraries and flows Xpandables.Generators.
- **Added** `RestRequestGenerator`: requests are completed in generated partial declarations (`IRestAttributeBuilder` from the `[Rest…]` attribute, stream deserializers); `RestRequestPartialAnalyzer` (XRR005) and the "Make partial" code fix (Xpandables.Generators.CodeFixes, shipped in Xpandables.Generators).
- **Removed** `AddXRestStreamDeserializers` (assembly scanning), the resolver machinery and the deserializer factory/provider layer; no reflection is left in Xpandables.Rests.
- **Fixed** `IRestRequestStreamPaged<T>` implements `ResultType`.
- **Fixed** (archived work ported) sends isolated from one another and from the root provider: immutable built requests, per-send values, the caller's scope for builders, composers and interceptors; no default request headers in failure results.
- **Fixed** (archived work ported) configuration errors throw `RestConfigurationException`; transport failures are 503/502; a request without parameters is sent; interceptors write into the sent message; the message is disposed on failure; retries for idempotent methods only; `Accept-Language` opt-in (`AddXRestAcceptLanguage`); binary bodies readable; conversions transfer what a response owns.
- **Fixed** Xpandables.Net `DefaultJsonSerializerContext.ResolveJsonTypeInfo` throws the documented `InvalidOperationException` for a type without metadata.
- **Fixed** (whole-branch review) built stream and paged requests are sent; a request whose values no composer handles throws; the factories compose from the caller's services only; XRR005 in generated code; an override of `Build` keeps priority; XRR003 for an unreachable stream element; hint names distinct by case; obsolete and experimental attribute members do not warn in generated code; struct requests can be sent; built-in composers are singletons; no shared `Empty` instances; one JSON-metadata error path.
- **Changed** `RestClient` rethrows the caller's cancellation; failures take the System.Net status mapping.
- **Added** an end-to-end client test harness and a Native AOT publish check.
- **Fixed** (final review) requests nested in generic types, attributes of other assemblies, literals, `AttributeUsage.Inherited`, several attributes (XRR004), each request its own deserializer; composers registered once.

### Xpandables.Data — D4 (finalisation)

- **Changed** SQL Server table-valued parameters are configured by the application (`ConfigureTableValuedParameter`); no reflection is left in Xpandables.Data.
- **Changed** Oracle SQL never repeats a placeholder; `BindByName` is not set.
- **Changed** SQLite writes bare table names (`SchemaAsAttachedDatabase` opts back in).
- **Fixed** savepoints: refused inside an ambient transaction, names checked per dialect; `HasActiveTransaction` covers an ambient transaction; participant and rollback-only commit rules.
- **Fixed** readers end their command, span and duration when they close; a flat interceptor keeps the telemetry options; the duration histogram survives a throwing span listener.
- **Fixed** a pagination request during an opening page waits for its total.
- **Fixed** value objects: operators on either side, Oracle `''` in sets, sets by primitive, cross-assembly registration, XDR006 location, probe order.
- **Added** container coverage (paged total, `EXISTS`, joins, compiled null slot, table-valued parameters) and an AOT publish check.
- **Fixed** Oracle, verified on an Oracle Free container: `Guid` bound as `RAW(16)` bytes; batch inserts with identity columns (`INSERT … SELECT … UNION ALL`).
- **Fixed** (final review) appends inside a `TransactionScope`; paged total per enumeration; Oracle raw SQL binding documented; a reader failing on close fails its command; `DateOnly`/`TimeOnly` sets; SQLite table sources; custom dialect savepoint limits; telemetry options kept after any registration; Oracle repeated paging slots.

### Xpandables.Data and Xpandables.Events — post-commit hook

- **Added** `IDataTransaction.OnCommitted(Action)`: runs after the outermost commit (joined transactions, savepoints, ambient `TransactionScope`), never after a rollback.
- **Fixed** `AggregateStore` joined to a caller's transaction wakes the scheduler after that transaction commits (it signalled before, and after a rollback too).

### Xpandables.Events — E2d

- **Changed** appending to a soft-deleted stream throws `EventStreamDeletedException` (a soft delete is a tombstone; a hard delete frees the id).
- **Fixed** `BusinessVersion` is counted on append and kept in snapshots (new `BusinessVersion` column; an unknown one replays the stream in full).
- **Fixed** `AggregateStore` post-commit steps no longer re-queue committed integration events when they fail; a failing scheduler signal is logged and the append succeeds.
- **Changed** one DI scope per publish without an ambient scope (none when the consumers come from the dynamic registry); the composite registry orders most-derived first across both registries.
- **Fixed** the scheduler breaker ignores runs where retries published, records failures on any exit, and settles every half-open probe (closed if anything published, open otherwise).
- **Improved** the publisher checks duplicate subscriptions in O(1) and invalidates only the snapshots a subscription change reaches.
- **Changed** MIGRATION's optional SQL Server key rebuild creates the clustered index first.

### Xpandables.Events — E2c

- **Fixed** an append and its outbox rows are always in the aggregate's transaction: the stores and `AggregateStore` share the keyed events unit of work (`AddXEventUnitOfWork`, `EventStoreServiceKeys.UnitOfWork`).
- **Removed** the store factory registration overloads and the obsolete `EventConsumerRegistry`, `AddXEventSubscriber(ServiceLifetime)` and `IEventSourcingExtensions.DequeueUncommittedEvents`; System.Events has no `[Obsolete]` member.
- **Removed** `IOutboxStore.DequeueAsync` (use `ClaimAsync`); `ClaimAsync`, `ReleaseAsync` and `CountParkedAsync` are plain interface members and `FailAsync` returns the ids it updated.
- **Changed** a consumer registered twice runs once.
- **Improved** publishing dispatches from per-type snapshots (about 7× faster, a third of the allocations); replay sorts only an out-of-order history (about 2× faster); the converters derive from one `JsonEventConverter<TDataEvent, TEvent>` base; the dynamic registry is polymorphic and cached.
- **Changed** scheduler health and the breaker count first attempts only; failures are recorded in one call and parked only when matched; `ClaimLease` must be positive; `CountParkedAsync` counts released rows over the limit.
- **Fixed** the E2b minors: inbox suspension that matched no row, savepoint rollback failures, PostgreSQL lost races under REPEATABLE READ.
- **Changed** `AggregateStateContext` construction and hook order; `AppendVersioningEvent` rejects another stream's event; a shared empty metadata dictionary.
- **Changed** scripts: snapshot index, SQL Server non-clustered GUID keys with clustered `Sequence`, redundant indexes dropped.
- **Added** System.Events.Benchmarks.

### Xpandables.Events — E2b

- **Fixed** the outbox claim re-tests eligibility and fences completion by claim id: no event published twice by two workers; the attempt counts at claim time; the lease covers the batch (`SchedulerOptions.ClaimLease`); `BatchSize` at most 1000.
- **Fixed** the scheduler: parallel publishing with one DI scope per event, a hard per-event timeout, no exception when `MaxConcurrentProcessors` grows at run time, health measured on the claimed events, all-failed runs count for the breaker, unattempted events released at shutdown, a signal during a backoff wakes the loop.
- **Added** parking: `SchedulerOptions.EventRetryBaseDelay`/`EventRetryMaxDelay`, a warning and `Scheduler.ParkedEvents` at `MaxSchedulerRetries`, `IOutboxStore.CountParkedAsync` and a `Degraded` health report; `IOutboxStore.ClaimAsync`/`ReleaseAsync`, `OutboxClaim`, `ClaimId` on completed/failed events.
- **Fixed** the inbox: expired leases reclaimed, retries claimed once, the first insert under a savepoint inside a transaction, suspension after `InboxOptions.MaxAttempts`, completion and failure fenced by claim id, `InboxOptions.Lease`; `InboxEventConsumerBehavior` throws `InboxEventDeferredException` instead of acknowledging an unprocessed event.
- **Fixed** subscriptions poll in their own scope, survive failures and honour `SubscribeToAllStreamsRequest.CommitLag`.
- **Added** `EventStreamConcurrencyException` for a stale expected version or a lost append race.
- **Added** `TimeProvider` support in the stores and the schedulers.

### Xpandables.Events — E2a

- **Fixed** a failed `AggregateStore` append loses nothing: a retry resends the events and the integration events; one append path for both overloads (integration events without domain events; consumer-added integration events in the same outbox).
- **Fixed** snapshots are written by the memento's own type with the stream version (they could not be read back); the snapshot policy counts crossed boundaries; `SnapshotFrequency <= 0` disables them.
- **Fixed** `Aggregate` assigns versions before running handlers; appending while replaying throws; `ExpectedStreamVersion` is the persisted version.
- **Fixed** `EventStore`: inclusive reads, `ExpectedVersion = null`, `AppendResult` bounds, `MaxCount = 0`, soft and hard deletes, non-domain events rejected.
- **Fixed** publishing: composite + event bus, one subscriber instance, sequential batches, consumers in a new scope without an ambient one, polymorphic consumer dispatch, the enricher's domain-event fallback, synchronous subscriber failures.
- **Fixed** the inbox is keyed per consumer; the table scripts match the entities (SQL Server defaults, SQLite drop, widths, `TIMESTAMPTZ`).
- **Added** `System.Events.IntegrationTests` (SQL Server and PostgreSQL through Testcontainers).

### Xpandables.Events — E1

- **Fixed** builds on Xpandables.Net and Xpandables.Data 10.1.0: the event entities are data records; no member requires unreferenced or dynamic code; version 10.1.0.
- **Changed** Xpandables.Events depends on Xpandables.Generators; `AddX{Assembly}EventConsumers()` is generated (inbox consumers wrapped); new `AddXInboxEventConsumer<TEvent, TConsumer>()`.
- **Removed** `AddXEventTypes`, `AddXEventConsumers`, `AddXEventConsumerInboxBehavior`, `AddXEventConverters(assemblies)` (now parameterless), `Aggregate.On<TEvent>(Delegate)`, `Aggregate.On(Type, Delegate)`.
- **Fixed** `AggregateStore` rolls back a cancelled append.
- **Fixed** `SqliteEventTableScripts`: `Sequence` defaults to 0, the inbox table has `EventName` and no `EventData`.
- **Added** (Xpandables.Generators) `EventConsumerRegistrationGenerator` (`XEC001`, `XEC002`).

### Xpandables.Handlers — generators re-review

- **Changed** Xpandables.Handlers depends on Xpandables.Generators directly (it already came through Xpandables.Net): the generated `AddX{Assembly}Handlers(HandlerBehaviors)` comes with the package.
- **Removed** `AddXRequestHandlers(assemblies)`, `AddXPipelineBehaviors(assemblies)` and the parameterless `AddXExceptionBehavior()`, `AddXAuthorizationBehavior()`, `AddXCachingBehavior()`; no member requires unreferenced or dynamic code.
- **Changed** deferred paged results (pre-behaviors, paged policy check) are built by `AsyncPagedEnumerable.Create`; a failed composition runs again on the next use, and cancelling the first use cancels the pre-behaviors or the policy check.
- **Changed** (Xpandables.Generators) `HandlerSourceGenerator` generates nothing in the assembly that declares the handler contracts.

### Xpandables.AsyncPaged — generators re-review

- **Changed** the paged LINQ operators are generated by Xpandables.Generators when the library builds (build-time
  reference, no package dependency); the checked-in `*.PagedOperators.g.cs` files and their drift test are gone. The
  public API is unchanged.
- **Fixed** the views `WithStrategy` returns from a factory-based enumerable (`Create(factory)`,
  `ReadFromJsonAsAsyncPagedEnumerable`) share one factory call — an HTTP body is read once — and apply their own
  strategy; disposing any view disposes the shared sequence.
- **Fixed** README: the JSON sample names the real methods; new AOT section.
- **Changed** (Xpandables.Generators) `PagedOperatorGenerator` is a registered generator gated on
  `[OwnsPagedOperators]`: it runs only when System.AsyncPaged builds.

### Xpandables.AsyncPaged — System.AsyncPaged review

- **Changed** the version of Xpandables.AsyncPaged to 10.1.0.
- **Fixed** `AsyncPagedEnumerable<T>`: `GetPaginationAsync` computes the pagination once and publishes it atomically (no more
  `SemaphoreSlim` pair); `GetAsyncEnumerator` no longer reads the pagination and the materialized items without
  synchronization. An enumeration that starts while the pagination of a factory-less `IAsyncEnumerable` source is
  being computed now waits for it instead of enumerating the source a second time.
- **Fixed** `AsyncPagedEnumerable<T>.WithStrategy` returned a view whose pagination materialized the source into
  the *original* instance, so `Create(singlePass).WithStrategy(x)` followed by the pagination and an enumeration
  consumed the source twice. Views now share the source, the pagination and the lifetime; disposing any of them
  disposes the source once.
- **Fixed** `AsyncPagedEnumerable<T>.DisposeAsync`/`Dispose` released the source while the pagination computation
  could still be enumerating it. Disposal now cancels the computation, waits for it to end (`Dispose` releases as
  its continuation), then disposes the source. A concurrent `DisposeAsync` call on a `WithStrategy` view sharing
  that same disposal now awaits and observes the first call's own outcome, including any exception it throws,
  instead of racing it with a second, independent release; a concurrent `Dispose()` call still just returns
  immediately, as it always did, but no longer starts that second release either. A call made after the release
  has already ended is always a no-op, through either method. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `AsyncPagedEnumerable.Create(IQueryable<T>, Func<IQueryable<T>, CancellationToken, ValueTask<long>>
  totalCountAsync, CursorOptions<T>? = null, PaginationStrategy = Manual)`: counts the `Skip`/`Take`-free query
  asynchronously instead of the blocking `LongCount()`. A literal `null` second argument to `Create(query, …)` is
  now ambiguous (CS0121). See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** paged JSON deserialization lost the pagination when a read boundary fell inside the `pagination`
  object; requested before the items, the pagination scan also consumed every item, so the sequence came back
  empty with an empty pagination. The reader now rewinds to the property name and waits for the whole value.
- **Fixed** `JsonSerializer.SerializeAsyncPaged(Stream, …)` completed its internal `PipeWriter` only on success;
  a throw from the pagination, the enumeration or the serialization leaked its pooled buffers. The writer is now
  completed on every path (with the exception when one escapes); the stream stays open.
- **Fixed** `JsonSerializer.DeserializeAsyncPagedEnumerable(Stream, …)` closed the stream only when the items
  were enumerated to the end; a sequence disposed after reading only its pagination kept the stream open.
  Disposing the sequence now closes it.
- **Fixed** paged JSON deserialization could mistake a nested property for the top-level one when a read
  boundary fell inside an unrecognized property's value (or inside a non-array `items` value): the reader
  resumed inside that value and read its own property names — including a nested `items` — as if they were
  top-level. Such a value now also rewinds to its property name and waits for the whole value, as `pagination`
  already did.
- **Fixed** `JsonSerializer.SerializeAsyncPaged`: the batch flushes of `FlushStrategy` only advanced the
  `PipeWriter` (`Utf8JsonWriter.FlushAsync` does not flush the pipe), so nothing reached the stream or the HTTP
  response before the last item and the whole payload was buffered in memory. Each batch now flushes the pipe;
  the cadence (`FlushStrategy`) is unchanged. Each batch flush also checks the resulting `FlushResult`: if the
  reader on the other end has completed or canceled, serialization stops enumerating the source instead of
  producing the rest of the payload into a dead pipe.
- **Fixed** `AsyncPagedEnumerable<T>.Dispose()` released its source only when the source was `IDisposable`; a
  source that is only `IAsyncDisposable` (every `IAsyncPagedEnumerable<T>` is) was never released by a
  synchronous `Dispose()`. `Dispose()` now releases it as `DisposeAsync()` does (`DisposeAsync()` first), starting
  the disposal without blocking; what is released after it waits for it to end, and so does a concurrent
  `DisposeAsync()` call. `Dispose()` throws a release failure only when the whole release completes synchronously;
  otherwise the failure goes to those `DisposeAsync()` callers. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy` and `ThenByDescending`:
  the ordered paged sequence wraps the BCL `IOrderedAsyncEnumerable<T>`. Keys are computed once per element and a
  `ThenBy` key is evaluated for every element; the output order is unchanged. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `ThenBy` and `ThenByDescending` with an asynchronous key
  (`Func<TSource, CancellationToken, ValueTask<TKey>>`, optional `IComparer<TKey>`) on
  `IOrderedAsyncPagedEnumerable<T>`. They keep the ordered sequence's pagination and strategy; before, such a call did not
  compile.
- **Added** `PagedOperatorGenerator` to Xpandables.Generators: a repository tool that writes the paged overload of
  every `System.Linq.AsyncEnumerable` operator not written by hand into
  `System.AsyncPaged/System.Linq/Generated/`. It is not registered with `[Generator]`: it never runs in a
  consumer's build, only in the System.Generators.Tests drift test. Diagnostics XPG001–XPG004.
- **Added** `OrderBy` and `OrderByDescending` with an asynchronous key on `IAsyncPagedEnumerable<T>`, generated by
  `PagedOperatorGenerator` into `System.Linq/Generated/OrderingExtensions.PagedOperators.g.cs`:
  `paged.OrderBy((x, ct) => …)` now stays paged instead of binding the BCL. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** the paged-operator drift test (System.Generators.Tests): it fails when
  `System.AsyncPaged/System.Linq/Generated/` is out of date; `XPANDABLES_REGENERATE=1` rewrites it.
- **Changed** paged `Take`, `Skip`, `TakeLast`, `SkipLast`, `Take(Range)` and `Chunk` are generated from
  `System.Linq.AsyncEnumerable`: a negative count gives an empty sequence (`Take`, `TakeLast`) or the source itself
  (`Skip`, `SkipLast`) instead of throwing, and `Take(Range)` stops exactly at the end index and streams ranges
  counted from the end. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** paged operator results now forward disposal: disposing a result disposes the paged source it wraps,
  once (sequences passed as `second`/`inner` are not disposed). Two results built on one source share it. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `Where`, `TakeWhile`, `SkipWhile` (sync, indexed, cancellation-aware) and `Select` are
  generated from `System.Linq.AsyncEnumerable`; the asynchronous `Select` parameter `selectorAsync` is renamed
  `selector`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `SelectMany` (13 overloads) is generated from `System.Linq.AsyncEnumerable`: BCL parameter
  names (`selector`, `collectionSelector`) and a `NullReferenceException` for a `null` inner collection. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `Concat`, `Union`, `Intersect`, `Except`, `Zip`, `Distinct`, `DistinctBy`, `DefaultIfEmpty`,
  `Cast`, `OfType`, `Prepend`, `Append` are generated from `System.Linq.AsyncEnumerable`: BCL parameter names
  (`first`, `second`), optional comparers, and `Except` enumerates `first` before `second`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `ExceptBy`, `IntersectBy`, `UnionBy` are generated from `System.Linq.AsyncEnumerable`: BCL
  parameter names (`first`, `second`), receiver validated first, `ExceptBy` enumerates `first` before `second`.
  See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `GroupBy` (8 overloads) is generated from `System.Linq.AsyncEnumerable`: a `null` key forms its
  own group instead of throwing, groupings are the BCL's read-only groupings, and `where TKey : notnull` is gone.
  See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `Join` and `GroupJoin` (4 overloads) are generated from `System.Linq.AsyncEnumerable`: receiver
  `outer`, optional comparer, `outer` enumerated first, `null` keys never match. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `LeftJoin` and `RightJoin` are generated from `System.Linq.AsyncEnumerable`: receiver `outer`,
  BCL enumeration order, `null` keys never match. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `CountBy`, `AggregateBy`, `Index` and `Shuffle` are generated from
  `System.Linq.AsyncEnumerable`: the comparer parameter is `keyComparer`, a `null` key in sync `AggregateBy`
  throws `ArgumentNullException`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** paged `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending` (sync) and `Reverse` are generated
  from `System.Linq.AsyncEnumerable`; `Order`/`OrderDescending` use the BCL type-parameter name `T`, and the sync
  `ThenBy`/`ThenByDescending(keySelector, comparer)` take `comparer = null`. The paged LINQ surface now mirrors all
  93 BCL overloads: 89 generated into `System.Linq/Generated/`, the 4 `ThenBy`/`ThenByDescending` hand-written.
- **Changed** the 19 overloads that duplicate a BCL-mirroring overload — `Distinct()`, `DistinctBy(keySelector)`,
  `Union`/`Intersect`/`Except(source, other)`, the three comparer-less `GroupBy`, `Join`, `GroupJoin`, the
  comparer-less `Order`/`OrderDescending`/`OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` and the
  `Func<T, ValueTask<bool>>` `Where`/`TakeWhile`/`SkipWhile` — are hidden from IntelliSense
  (`[EditorBrowsable(Never)]`) and forward to the aligned overloads, so they behave exactly like them. `GroupBy`,
  `Join` and `GroupJoin` no longer constrain `TKey : notnull`. Nothing is removed.
- **Fixed** `MaterializeAsync()` reported `PageSize` = item count and `CurrentPage` 1 (an empty source: `PageSize` 0
  with `CurrentPage` 1). It now uses `Pagination.FromTotalCount`, like `ToMaterializedAsyncPagedEnumerableAsync`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `WithManualPagination`, `WithPageAwarePagination` and `WithItemAwarePagination` name their receiver
  `source`; their aliases `WithNoStrategy`, `WithPerPageStrategy` and `WithPerItemStrategy` are hidden from
  IntelliSense. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** the documentation of `ArgumentType` (what it is for, and that it reports the call site's `T`) and of
  `QueryPaginationNormalizer.ExtractSkipTake`/`RemoveSkipTake` (which Skip/Take calls they see, including the ones in
  subqueries).
- **Fixed** `WindowedMin`/`WindowedMax` allocated one linked-list node per element and threw
  `NullReferenceException` on `null` values: the monotonic deque is a ring buffer allocated once per enumeration and
  compares through `IComparer<TValue>`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `WindowedMin`/`WindowedMax(source, windowSize, selector, IComparer<TValue>? comparer = null)`, without the
  `IComparable<TValue>` constraint.
- **Fixed** the windowing operators (`Window`, `WindowedSum`, `WindowedAverage`, `WindowedMin`, `WindowedMax`,
  `Pairwise`, `Scan`) did not dispose their source when disposed. Their documentation now states the pagination they
  forward, the checked overflow of the `int`/`long` sums, the rounding drift of the sliding `double` sum, and that
  `Scan(seed, func)` emits the seed first.
- **Added** cancellation-aware asynchronous overloads of the windowing operators: `WindowedSum` (`int`, `long`,
  `double`) and `WindowedAverage` with `Func<TSource, CancellationToken, ValueTask<…>>`, `WindowedMin`/`WindowedMax`
  with `Func<TSource, CancellationToken, ValueTask<TValue>>` and an optional comparer, `Pairwise` with
  `Func<TSource, TSource, CancellationToken, ValueTask<TResult>>` and `Scan` with
  `Func<TSource, TSource, CancellationToken, ValueTask<TSource>>`. The selector receives the enumeration's token.
- **Changed** the `JsonSerializerContext` overloads of the paged JSON APIs (`SerializeAsyncPaged`,
  `ReadFromJsonAsAsyncPagedEnumerable`) resolve the `JsonTypeInfo<T>` through one helper, so a type missing from the
  context throws the same exception with the same message on every path.
- **Tests** the paged surface is guarded per overload: every deferred `System.Linq.AsyncEnumerable` overload must
  have a paged counterpart with the same CLR shape (the four async ordering gaps would now fail), and a public-API
  snapshot (PublicApiGenerator, test-only) pins the library's API, including the members hidden from IntelliSense.
- **Fixed** a synchronous `Dispose()` of a sequence returned by the `Stream` overloads of
  `JsonSerializer.DeserializeAsyncPagedEnumerable` left a faulted background task unobserved when closing the stream
  failed, so the failure surfaced as `TaskScheduler.UnobservedTaskException`; the task is now marked observed.
- **Added** `Pagination.FromSkipTake(int? skip, int? take, long? totalCount)`: page `skip / take + 1` of size `take`, a
  negative or missing total is unknown, a total above `int.MaxValue` is clamped. Used by Xpandables.Data for paged
  queries.

### Xpandables.Handlers — System.Handlers review

- **Changed** the version of Xpandables.Handlers to 10.1.0; the package description now says what it contains.
- **Changed** tests: `System.Handlers.UnitTests` is merged into `System.Handlers.Tests`; the public API is pinned by a
  snapshot test.
- **Fixed** the pipelines sorted the behavior array the container returned in place; Microsoft.Extensions.DependencyInjection
  caches that array per scope, so one dispatch reordered what the next caller resolved. The array is copied before it is
  sorted, and a non-array sequence is materialized once (transient behaviors were built twice).
- **Changed** stream and paged requests run their pre-behaviors, and `CreateStreamAsync` resolves the handler at the call.
  See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** a cached response was served to a caller who failed authorization: the default order ran caching outside
  authorization. Authorization now runs first, and the stream and paged built-ins are ordered too.
- **Added** `HandlerOptions.PipelineOrder.BehaviorType`: order a behavior by type or generic type definition. The
  `HandlerOptions` properties are no longer `required`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `IMediator` no longer re-enters the ambient request scope when it is already the current one: a nested
  dispatch in the same scope allocates nothing for the scope (a synchronous typed dispatch without behaviors allocates
  0 bytes).
- **Added** typed `IRequestProvider.TryGetHandler<TResponse>(Type, out …)`, `TryGetStreamHandler<TResponse>(Type, out …)`
  and `TryGetStreamPagedHandler<TResponse>(Type, out …)` over a frozen type map; the `Delegate`-returning members are
  obsolete. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `IAuthorizedRequest.PolicyName` was never evaluated. The new `IPipelinePolicyEvaluator` evaluates it; a
  request that names a policy with no evaluator registered is denied. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** an unauthenticated caller gets `AuthenticationException` (401) instead of `UnauthorizedAccessException`
  (403). The four authorization behaviors share one guard that no longer copies the roles or allocates a delegate per
  call.
- **Fixed** the exception behaviors turned a cancelled request into a normal response, wrapped the handler's exception
  in an `AggregateException` (a 404 became a 500), lost the stack trace of stream failures and never disposed the paged
  source. Stream and paged variants now share one guarded iterator. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** the caching behavior: request types sharing a `CacheKey` shared an entry, a `null` response was never
  served from the cache, a size-limited `IMemoryCache` threw on every write, and a failed `Result` stayed cached.
  **Added** `ICacheableRequest.ShouldCache(object?)`. The void `CachingBehavior<TRequest>` is documented as command
  de-duplication. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** closed, Native-AOT-safe overloads for the built-in behaviors and typed stream/paged exception-handler
  registrations; the open-generic built-in registrations are `[RequiresDynamicCode]` and idempotent. Assembly scanning
  runs over one rule table shared by `AddXRequestHandlers` and `AddXPipelineBehaviors`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `HandlerSourceGenerator` (Xpandables.Generators) is split into parser, model and emitter with a
  value-equatable model (an unrelated edit leaves the output cached). It emits one
  `{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(HandlerBehaviors)` per assembly, with closed types for every
  shape, open-generic behaviors closed per request, and the built-ins selected by the new `HandlerBehaviors` flags. It
  no longer emits `GeneratedMediator`; the pipeline cache types are internal. Diagnostics `XHG001`–`XHG003` replace
  `HNR001`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** documentation: the README of Xpandables.Handlers is rewritten (every sample compiles), the handler section
  of the Xpandables.Generators README describes the new output, and the `CA1711`/`CA1033` suppressions carry a
  justification.
- **Fixed** (final review) custom `HandlerOptions` that did not list the built-ins lost their order: every behavior the
  options do not match now keeps its `HandlerOptions.Default` order. The stream and paged exception behaviors pass the
  handler's sequence through when no exception handler is registered. The generator no longer references a private
  nested request (CS0122) and no longer drops a partial handler whose base list is on a later declaration.

### Xpandables.Data — System.Data review (D1)

- **Changed** the version of Xpandables.Data to 10.1.0.
- **Changed** tests: System.Data.Tests executes the generated SQL against an in-memory SQLite database, and the
  public API is pinned by a snapshot test.
- **Fixed** compiled-query plans were published through a non-atomic `Nullable<SqlQueryResult>`: concurrent first use
  of a shared compiled query threw `NullReferenceException`. A nullable argument bound to `null` now matches `NULL`
  rows, and arithmetic on a paging argument outside the expression throws instead of binding another argument. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `Contains` over an enum or nullable array threw `NotSupportedException` on .NET 10 (C# 14 binds it to
  `MemoryExtensions.Contains` with a comparer argument). A `null` inside a `Contains` set now matches `NULL` rows
  (`IN (…) OR col IS NULL`), as the same C# expression does.
- **Fixed** `BuildCount` of a `Distinct()` query counted rows instead of distinct rows (paged totals were wrong on
  every dialect). **Fixed** paging over a subquery source containing `ORDER BY` produced invalid SQL on SQL Server and
  Oracle; `AppendPaging` receives an `hasOrderBy` flag (breaking for custom dialects, see
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md)).
- **Added** `IDataSqlBuilder.BuildSelect(query, int? limit)` (a row limit merged with the query's own) and
  `IDataSqlBuilder.BuildExists(query)` (`SELECT CASE WHEN EXISTS (…) THEN 1 ELSE 0 END`), as default interface members
  implemented by every built-in dialect.
- **Fixed** a self-join bound both sides of its `ON` predicate to the base table (wrong rows, no error): join
  predicates bind by position (`BuildJoinBindings`). **Fixed** a client-evaluated projection over joined entities with
  columns of the same name gave each entity the last table's values: the SELECT now carries
  `SqlQueryResult.ProjectionLayout`, and the new `IDataSqlMapper.MapToResult(query, reader, projectionLayout)` reads each
  entity from its own columns. Table aliases must be identifiers and unique (`ArgumentException`).
- **Fixed** string concatenation, `Math.Log`/`Log10`/`Ceiling`, `%`, `&`, `|`, PostgreSQL `Millisecond`/`Second`, SQLite
  `.Date`, case handling of string methods (SQLite, Oracle, ordinal on SQL Server and MySQL) and PostgreSQL `DateTime`
  parameters now mean what the C# expression means on every dialect; the dialects gain `TranslateConcat`,
  `TranslateModulo`, `TranslateBitwiseAnd`, `TranslateBitwiseOr` and `TranslateMathFunction` hooks. Verified against
  PostgreSQL 16, MySQL 8.4 and SQL Server 2022 by System.Data.IntegrationTests. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** expressions whose SQL dropped part of the C# meaning now translate exactly or throw
  `NotSupportedException`: `Trim`/`TrimStart`/`TrimEnd` with characters (new `TranslateTrim(operand, characters, count)`
  overloads), a `StringComparison` held in a variable, `enum.ToString() == "Name"`, `IndexOf` with a start index,
  `Math.Round` without `MidpointRounding.AwayFromZero`, and `SqlFunctions.Exists` with a non-literal text. The MySQL
  `LIKE … ESCAPE '\'` literal is escaped (new `EscapeStringLiteral` hook). `DataSqlBuilderOptions` are validated.
  Translation time is linear in the size of the expression (it was quadratic). See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** `DataSqlBuilderBase`, the five dialect builders, `DataSqlBuilderFactory`, `AddXDataSqlBuilderOptions` and
  the joined `Where`/`OrWhere`/`WhereNot` overloads are no longer `[RequiresDynamicCode]`: building SQL is Native AOT
  safe (constant folding interprets, it does not compile). `DataQuery.For` roots the `decimal` operators, so
  `p => p.Price > 15m` works after trimming. Two joined predicates naming different entities must be written in one
  lambda. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** scalar mapping: `DateOnly`, `TimeOnly`, `TimeSpan`, `byte[]`, `char`, `Int128`, `UInt128` and `Half` are
  scalars for the mapper and for the classification of selectors, and a server-evaluated scalar selector of any shape
  (`p.Price * 2`, `SqlFunctions.Count()`, `p.Name.ToUpper()`) reads its value instead of returning the default. The
  mapper resolves columns with the builder's rule (`[Column]` first, `[NotMapped]` never bound), throws when a result
  type receives no column or a `NULL` meets a non-nullable constructor parameter, converts enums from
  `decimal`/`double` and `DateOnly` from `DateTimeOffset`, and reports every conversion failure as
  `InvalidCastException`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `DataRepository`: raw selectors run client side; `InsertAsync<TIdentity>` converts the returned key (MySQL
  `LAST_INSERT_ID()`, Oracle output parameter); inserts skip `[Timestamp]` and computed columns; `QueryFirst*`/
  `QuerySingle*` request one or two rows; `ExistsAsync` uses `EXISTS`; batch inserts are split by the new
  `MaxParametersPerCommand`/`MaxRowsPerInsert` builder properties and run in a transaction of their own when the caller
  has none. SQLite batches use statements of 999 parameters (20000 rows: 12 s → 0.5 s). The insert code of the five
  dialects shares one renderer. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** tests: the public API snapshot ignores compiler-generated state-machine attributes.
- **Fixed** `QueryPagedAsync`: the total is read from a `COUNT(*) OVER()` column of the page itself, so it is known
  before (a COUNT), during (from the first row) and after enumeration — it used to be unknown while the page streamed.
  DISTINCT, GROUP BY and compiled queries count before the page is read; an empty page counts after it. The page and
  size come from `Pagination.FromSkipTake`.
- **Fixed** interceptor isolation (a throwing interceptor is traced and ignored; the failure callback gets
  `CancellationToken.None`), one read loop for every query method, `ArgumentNullException` for a null accessor, and
  readable log text: `DataLoggingCommandInterceptor` templates used U+FFFD where a dash was meant, and
  `IDataCommandInterceptor.cs` was saved as Windows-1252; both are UTF-8 now. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `DataConnectionScope.BeginTransaction()` (sync) opens the connection like `BeginTransactionAsync`;
  `AddXDataRepositoryKeyed<TRepository, TImplementation>(key)` registered an unkeyed service; `DataConnectionFactoryProvider`
  strips `Provider=` and requires a provider (no SqlClient fallback); the DI methods registering reflection-based
  services are annotated for trimming and AOT consistently. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** dependencies to the `Microsoft.Extensions.*.Abstractions` and `Options` packages; the trimming and AOT
  requirements of the reflection mapper moved from the repository and unit-of-work types to the members that
  materialise rows; stale `GlobalSuppressions` entries and `<Pending>` justifications fixed. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** (final review) joins after a self-join, Oracle positional binding of repeated placeholders
  (`BindByName`), `Math.Round` on floating-point values (now rejected), COUNT over DISTINCT/GROUP BY on SQL Server and
  Oracle, Oracle `INSERT ALL` batch size, `enum.ToString()` and non-string concatenation (now rejected unless exact),
  `string.Concat` null handling, and paging-slot arithmetic below the first marker. Verified on PostgreSQL, MySQL and
  SQL Server (45 container tests). See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
### Xpandables.Data — System.Data review (D2)

- **Changed** `DataConnectionFactory` is backed by a `DbDataSource`: the new `DataConnectionFactory(DbDataSource,
  SqlDialect)` borrows one you built (for example an `NpgsqlDataSource`); the connection-string constructors build one
  with `DbProviderFactory.CreateDataSource` and own it. The factory is `IDisposable`/`IAsyncDisposable` and exposes
  `DataSource`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** nested transactions join the active one (participant commit no-op; rollback marks the outer
  rollback-only, whose commit rolls back and throws); `DataTransaction.IsRollbackOnly`; default isolation
  `IsolationLevel.Unspecified`; a second commit or rollback names the state. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** savepoints: `IDataConnectionScope.BeginSavepointAsync(name?)` / `BeginSavepoint(name?)` roll back part of a
  transaction (committing releases the savepoint); without an active transaction they begin one. Names are identifiers
  only. Verified on PostgreSQL, MySQL and SQL Server.
- **Changed** an ambient `System.Transactions` transaction is respected: `BeginTransaction(Async)` returns a handle of the
  ambient transaction (commit no-op, rollback rolls it back) instead of starting a conflicting local one, and a batch
  insert does not open its own. Verified with `TransactionScope` on SQL Server.
- **Fixed** a batch insert whose rollback failed threw the rollback's exception instead of the insert's; the original is
  rethrown and the rollback failure traced.
- **Fixed** one connection per request: a DI-resolved unit of work borrows the DI scope's `IDataConnectionScope`, shared
  with injected repositories and `GetRepository<T>()`; new `DataUnitOfWork(IDataConnectionScope, …)` constructor;
  `AddXDataUnitOfWork()` resolves with only a connection factory and a SQL service accessor, and no longer forces the
  logging interceptor. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `DataCommandInterceptorChain`: every interceptor added with `AddXDataCommandInterceptor<T>()` (or the
  logging one) runs in order, isolated, failures logged through `ILogger` (cancellations at Debug);
  `DataTelemetryOptions` (`RecordCommandText`). See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** telemetry: an `ActivitySource` and a `Meter` named `Xpandables.Data` emit one client span and one
  `db.client.operation.duration` measurement per command, with `db.system.name`, `db.operation.name`,
  `db.collection.name` and `error.type`; `db.query.text` only when `DataTelemetryOptions.RecordCommandText` is set.
  Nothing is created without a listener, and a throwing listener never fails a command.
- **Added** `services.AddXData(data => …)` and keyed `services.AddXData(key, data => …)`: one call registers a database
  end to end (connection factory, scoped connection scope shared by the unit of work and repositories, SQL service
  accessor derived from the dialect, repositories, interceptor chain, telemetry). `DataBuilder`: `UseDataSource`,
  `UseSqlServer`/`UsePostgreSql`/`UseMySql`/`UseOracle`/`UseSqlite`, `UseConnectionStringName`, `ConfigureSqlBuilder`,
  `AddRepository`, `AddInterceptor`, `AddLogging`, `ConfigureTelemetry`. A keyed database never sees another's scope,
  SQL builder or interceptors.
- **Changed** `IDataExtensions` is split into partial files by concern (connections, SQL services, repositories, unit of
  work, interceptors); every flat `AddXData*` method keeps its signature and behaviour.
- **Fixed** `DbProviders.RegisterIfNotExists` could register a provider twice and report `true` to two concurrent
  callers; `DbProviders.TryGetFactory` annotates its `out` factory `[NotNullWhen(true)]`.
- **Fixed** trimmed and Native AOT applications without Oracle got an IL2035 warning from a `DynamicDependency` naming
  ODP.NET (added for `BindByName` earlier in 10.1.0); it is removed.
- **Fixed** (final review) an ambient-transaction handle disposed without a commit now aborts the ambient transaction;
  a connection opened before a `TransactionScope` is enlisted by `BeginTransaction(Async)` (it ran outside the
  transaction before; verified on SQL Server); an unreleased savepoint disposed after its transaction completed no longer
  throws; every `DataUnitOfWork` DI overload resolves (constructor ambiguity); `DataBuilder.AddRepository<TService,
  TImplementation>` passes only the arguments the repository takes; flat `AddXDataRepositoryKeyed<T>(key)` and
  `AddXDataUnitOfWorkKeyed<DataUnitOfWork>(key)` use the `AddXData(key, …)` database when one exists; a directly
  registered interceptor joins the chain instead of being replaced; `DataConnectionFactoryProvider` builds each factory
  once and disposes them with itself.

### Xpandables.Data — System.Data review (D3a)

- **Changed** entities and raw-SQL result types are data records: `[DataRecord]` on the type, or
  `[assembly: DataRecord(typeof(T))]`. Xpandables.Generators generates each record's `DataRecordMetadata<T>` (table,
  columns, keys, constructors, row reader) and a module initializer registers it in `DataRecords`; nothing is
  discovered by reflection. Build errors `XDR001`–`XDR004`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `DataRecordAttribute`, `DataRecords`, `DataRecordMetadata`/`DataRecordMetadata<T>`, `DataColumnMetadata`,
  `DataColumnGeneration`, `DataConstructorMetadata`, `DataRecordPlan` and `DataRecordValue`.
- **Changed** the mapper reads records through their generated readers, with the constructor and column ordinals
  resolved once per reader; projections to anonymous types and DTOs are compiled from the selector alone (server
  projections read their columns by position) and cached by selector shape, with constants passed as arguments, so a
  query rebuilt on every call compiles once per shape. The reflection mapper is removed.
- **Changed** the SQL builders take tables, columns, identities and parameter values from the generated metadata;
  `IsDatabaseGeneratedIdentity(DataColumnMetadata)`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** no public member requires unreferenced or dynamic code; `[DynamicallyAccessedMembers]` remains only as
  `PublicConstructors` on DI implementation types. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `IDataRepository<TData>.UpdateAsync(entity)`/`DeleteAsync(entity)` and
  `IDataSqlBuilder.BuildUpdateByKey`/`BuildDeleteByKey`: match by every key and concurrency token; a `[ConcurrencyCheck]`
  `int`/`long` version is incremented in the row and on the entity; no matching row throws `DBConcurrencyException`.
  Verified on PostgreSQL, MySQL and SQL Server (`rowversion`).
- **Changed** the 36 `CompiledDataQueryExtensions` overloads are generated at build time (same public API).
- **Changed** `AddXDataRepositories(lifetime, assemblies)` is replaced by the generated
  `AddXDataRepositoriesGenerated(lifetime)`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Changed** Xpandables.Data depends on Xpandables.Generators (analyzers included); Xpandables.Generators is no longer a
  development dependency. Verified by packing both and publishing a Native AOT consumer that references Xpandables.Data
  only: generated metadata, 0 trimming or AOT warnings, correct results.
- **Fixed** under Native AOT, a compiled-query argument slot's nullability no longer calls `NullabilityInfoContext`
  (disabled in trimmed applications): the slot is treated as nullable, which gives the NULL-safe comparison.
- **Fixed** `Select(o => new { Order = o, o.Id })` failed in the SQL builder; a selector with an entity argument inside
  `new { }` is evaluated on the client.

### Xpandables.Data — System.Data review (D3b)

- **Added** `DataSqlBuilder`, one translator for every dialect, constructed from a `SqlDialectDefinition`: the dialect's
  data and a small set of hooks. `SqlServerDialect`, `PostgreSqlDialect`, `MySqlDialect`, `OracleDialect` and
  `SqliteDialect` are public and derivable (shared instances `SqlDialectDefinition.SqlServer`, …); `SqlWriter`,
  `SqlFragment`, `SqlValueSet`, `SqlIdentityInsert`, `SqlTrimKind`, `SqlLikeKind` and `SqlBitwiseKind` serve the hooks.
- **Changed** `MsDataSqlBuilder`, `PostgreDataSqlBuilder`, `MyDataSqlBuilder`, `OracleDataSqlBuilder` and
  `LiteDataSqlBuilder` derive from `DataSqlBuilder` (same constructors). **Removed** `DataSqlBuilderBase`. See
  [BREAKING-CHANGES.md](./BREAKING-CHANGES.md) and the "Custom SQL builders" guide in [MIGRATION.md](./MIGRATION.md).
- **Changed** every statement is written once into one buffer: build time is linear in the size of the expression (a
  10,000-term `OR` and a 10,000-deep concatenation append at most twice their SQL length). Measured with
  `QueryBenchmarks` (MediumRun): `BuildSelect` on a pre-built query 2.16 µs / 5,624 B → 1.99 µs / 4,496 B, building and
  translating 7.16 µs / 10,382 B → 6.75 µs / 9,692 B, `BuildCount` 3,112 B → 2,816 B; the immutable query builder costs
  2.0 µs / 3,720 B → 2.1 µs / 3,960 B; compiled queries are unchanged.
- **Changed** parameter names follow the SQL text (`@p0`, `@p1`… in the order the placeholders appear); paging, `TOP`,
  INSERT and output parameters keep their names.
- **Changed** `DataQueryBuilder<TData>` is immutable (`[Pure]` methods returning a new builder); `Having` twice combines
  with `AND`; joined predicates combine in any order and an incompatible pair throws at `Build()`/`Select`.
- **Added** analyzer warning `XDQ004` (Xpandables.Generators): a `DataQueryBuilder<TData>` call whose result is dropped
  changes nothing, and is reported.
- **Added** `DataBuilder.UseSqlDialect(SqlDialectDefinition)`: `AddXData` writes the database's SQL with a custom dialect
  definition, with the `ConfigureSqlBuilder` options.
- **Fixed** a predicate folded away (`x == 5 && emptyList.Contains(y)` → `(1 = 0)`, or a `WHERE` that is always true)
  no longer leaves parameters that the SQL does not name.
- **Changed** `DataSqlBuilderOptions.UseRelationalNullSemantics` is replaced by `NullSemantics` (`Relational`, the
  default, or `CSharp`); under `CSharp` a nullable enum compared through `ToString()` matches C# (`== ""` is `IS NULL`,
  `!= "Name"` keeps NULL rows).
- **Added** `DataQueryArgs.Register<TArgs>(placeholder, slotNames, nullableSlots)`: the `[DataQueryArgs]` generator
  records each slot's nullability, and the builder no longer reads `NullabilityInfoContext`, so the SQL is the same in a
  trimmed application.
- **Fixed** Oracle: comparisons and string tests with `""` follow C# (`''` is NULL there): `IS NULL`/`IS NOT NULL`, and
  `IsNullOrWhiteSpace` as `TRIM(x) IS NULL`.
- **Fixed** a nullable enum on a text column is bound by name in predicates, INSERT and UPDATE, like a non-nullable one.
- **Fixed** an override of `BuildSelect(query)` was bypassed by `First`, `Single`, `Exists` and paging: the builder has no
  overridable member any more.

### Xpandables.Data — System.Data review (D3c)

- **Added** `[DataValue]` value objects (`DataValueAttribute`, `DataValues`): the generator registers each type's
  conversions, and a data value is a column (key included), a predicate operand (`o.Id == id`, `ids.Contains(o.Id)`,
  `o.Id.Value > 3`), a compiled-query argument and a result (`Select(o => o.Id)`, `QueryRawAsync<OrderId>`), always bound
  as its primitive. `DataColumnMetadata.ValueType` names the declared type.
- **Removed** the reflection over `op_Implicit` in the parameter binder and its trimming suppression.
- **Added** read-back of database-generated columns: `InsertAsync(entity)` sets identity, computed and row-version
  columns, `UpdateAsync(entity)` the computed and row-version ones, in the same round trip on every dialect
  (`SqlDialectDefinition.WriteInsertReturning`/`WriteUpdateReturning`, `SqlInsertReturning`, `SqlUpdateReturning`,
  `SqlReturnedColumn`, `SqlQueryResult.GeneratedColumns`, `DataRecordMetadata<T>.SetValue`,
  `DataRecordValue.Convert<T>`). **Removed** `SqlIdentityInsert` and `WriteInsertWithIdentity`.
- **Changed** `SqlFragment.IsZero` → `IsLiteralZero`; **added** a public `SqlWriter(SqlDialectDefinition)` constructor,
  `SqlWriter.Literal` and a public `SqlValueSet.CreateParameter`.
- **Fixed** `"abc".Contains(col)` was translated as the reverse test (it throws now); `IndexOf("")` is `0`; Oracle
  `Length` and empty strings in sets follow C#; a null member read while evaluating a captured value, and a literal
  `Page` overflow, throw clear exceptions; a data value's own ordering operators throw.
- **Fixed** a selector whose parameter is a base type shared by two entities threw `InvalidCastException` on the second;
  a selector instance is no longer re-walked when its query runs again; a server projection looks up its result type
  once per reader instead of once per row; discarding folded-away SQL is linear.
- **Fixed** `SqlServerDialect.WritePaging` ignored a take without a skip when a subclass turned `TOP` off.

### Xpandables.Generators — System.Data review (D3c)

- **Added** `DataValueGenerator` (`XDV001`–`XDV003`) and the diagnostics `XDR005` (generated column without a setter,
  warning) and `XDR006` (two properties mapped to one column).
- **Fixed** the data record generator: keyword property names, `[Obsolete]` properties, constructors taking a ref
  struct, pointer or by-reference parameter, structs with `required` members (`XDR003`), a `[NotMapped] new` property
  hiding the base one, and generated class names that collided (`A.B_C` / `A_B.C`).
- **Changed** the handler and service registration generators do no work in a compilation without their contracts.

## v10.0.15 - 2026-09-12

### Xpandables.Data — compiled queries and a clearer name for the query object

- **Renamed** `IDataSpecification` → `IDataQuery`, `DataSpecification` → `DataQuery`,
  `DataSpecificationBuilder` → `DataQueryBuilder`, `IJoinSpecification` → `IJoinClause` and
  `OrderSpecification` → `OrderClause`. The type describes a full query (projection, joins, grouping,
  ordering, paging), not a predicate; the *Specification* name now belongs only to
  `System.Validations`. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** compiled queries: `DataQuery.Compile(...)` runs the fluent factory once, property reads
  off the argument type — your own `IDataQueryArgs` record, or a ready-made `DataQueryArgs<T1..T8>`
  holder — become SQL parameter placeholders, and `Bind(...)` fills them at execution time. An `int` slot also drives `Skip`, `Take`, `Top` and `Page`, which are then
  parameterised rather than inlined. The SQL is produced once per `IDataSqlBuilder`; the repository
  skips translation entirely. `BuildSelect` drops from 2.5 µs / 6 KB to about 100 ns / 0.5 KB per call.
- **Replaced** `DataQuery.For<T>(string source)` by `For<T>(DataQuerySource)`. The string overload
  guessed the source's nature from its text — `Contains("SELECT")` — and quoted everything else as
  an identifier, so `For<T>("dbo.GetOrders()")` produced `FROM [dbo.GetOrders()]`. `DataQuerySource`
  states the kind: `Table(name, schema)` is quoted by the dialect, `Raw($"…")` and `Subquery($"…")`
  keep their text and turn interpolated values into parameters, `Subquery(IDataQuery)` translates a
  nested query with shared parameters. The SQL-injection caveat on the source is gone with the
  unparameterised path. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Fixed** `QuoteIdentifier` in the five dialects to escape the closing quote character inside a
  name (`a]b` → `[a]]b]`) instead of only trimming outer quotes.
- **Changed** `DataSqlBuilderBase.AppendPaging` to receive rendered operands (`string?`) instead of
  `int?`, so a dialect emits a parameter reference and a literal the same way. Custom dialects must
  update the override. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).
- **Added** `SqlParameter.ArgumentIndex`, `ArgumentTransform` and `IsArgument`; applying an unbound
  placeholder to a command throws.
- **Improved** the mapper: a client-side selector is now compiled once per expression instance and
  shared across readers, instead of once per `QueryAsync`. Materialising 100 rows through an
  untranslatable selector drops from 203 µs to 22 µs when the query is compiled or held in a static
  field.
- **Renamed** the `Xpandables.Handlers.Generators` package to `Xpandables.Generators`: one analyzer
  package now carries every Xpandables source generator. Generators have no runtime dependency and
  react only to the types of their own library, so a single package costs nothing for libraries a
  project does not use. Update the package reference; the generated code is unchanged.
- **Added** `[DataQueryArgs]` and the `DataQueryArgsGenerator` in `Xpandables.Generators`: a
  `partial` argument type gets its `IDataQueryArgs` implementation, `ReadSlots()` and a registration
  of its slot order with a constructor-based placeholder factory, all generated at build time, with
  diagnostics XDQ001–XDQ003 for shapes that could not work. The library discovers nothing about an
  argument type at run time — no reflection, no `GetUninitializedObject`, no compiled lambda — so
  Native AOT behaves exactly like the JIT. A type written without the generator is registered with
  `DataQueryArgs.Register<T>(placeholder, slotNames)`; an unregistered type is rejected by `Compile`.
- **Added** the `System.Data.Benchmarks` project (BenchmarkDotNet) behind these numbers.

## v11.1.0 - 2026-08-10

### Xpandables.AsyncPaged — paged LINQ now shadows the BCL names

- **Renamed** every `IAsyncPagedEnumerable<T>` operator to its `System.Linq.AsyncEnumerable` name,
  dropping the `Paged`/`PagedAsync` suffix. The paged overload wins on the receiver conversion, so
  `source.Where(...).Select(...)` stays paged instead of silently degrading to `IAsyncEnumerable<T>`.
- **Added** `IOrderedAsyncPagedEnumerable<T>` with `ThenBy` and `ThenByDescending`. Multi-key ordering
  applies all keys in a single **stable** sort; previously it was unstable and `ThenBy` was unreachable.
- **Added** the operators that had no paged counterpart: `Order`, `OrderDescending`, `ExceptBy`,
  `IntersectBy`, `UnionBy`, `LeftJoin`, `RightJoin`, `CountBy`, `AggregateBy`, `Index`, `Shuffle`,
  and `Take(Range)`.
- **Completed** overload parity with the BCL — indexed and cancellation-aware asynchronous selectors
  for `Select`, `Where`, `TakeWhile`, `SkipWhile`, `SelectMany`, `DistinctBy`, `GroupBy`, `Join`,
  `GroupJoin`, `LeftJoin`, `RightJoin`, `AggregateBy`, and the three-sequence `Zip`.
- **Removed** three non-BCL overloads that became ambiguous under lambda inference, and narrowed
  `Cast`/`OfType` to a single type argument. See [BREAKING-CHANGES.md](./BREAKING-CHANGES.md).

## v10.0.1 - 2026-02-20

﻿# 📦 Xpandables.Net

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Results.svg)](https://www.nuget.org/packages/Xpandables.Results)

**A comprehensive, modular .NET library for building modern, scalable applications with clean architecture patterns**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Documentation](#-documentation) • [Architecture](#-architecture) • [Contributing](#-contributing)

---

## 📋 Overview

**Xpandables.Net** is a powerful, production-ready library ecosystem designed to accelerate .NET application development while promoting best practices, clean architecture, and maintainable code. Built with **.NET 10** and leveraging the latest C# language features, it provides a rich set of tools for enterprise-grade applications.

### 💡 Philosophy

- **🧩 Modular Design**: Pick only what you need - each package is independently versioned and maintained
- **⚡ Performance First**: Built for high-performance scenarios with AOT compatibility
- **🔒 Type Safety**: Leverage strong typing to catch errors at compile time
- **✅ Testability**: Designed with unit testing and integration testing in mind
- **📖 Well Documented**: Comprehensive XML documentation for IntelliSense support

---

## 🎯 Key Features

### Core Capabilities

| Feature | Description | Package |
|---------|-------------|---------|
| ✅ **Result Pattern** | Robust error handling with HTTP-aware result types | [Xpandables.Results](./System.Results/README.md) |
| 🎁 **Optional Values** | Null-safe optional value handling (like Rust's Option) | [Xpandables.Optionals](./System.Optionals/README.md) |
| 📡 **Mediator Pattern** | CQRS and request/response pipeline implementation | [Xpandables.Results.Tasks](./System.Results.Tasks/README.md) |
| 🔗 **Pipeline Decorators** | Validation, transaction, and event decorators | [Xpandables.Results.Pipelines](./System.Results.Pipelines/README.md) |
| ✔️ **Validation** | Flexible validation framework with specifications | [Xpandables.Validation](./System.Validation/README.md) |
| 💾 **Repository Abstractions** | Generic repository and unit of work interfaces | [Xpandables.Entities](./System.Entities/README.md) |
| 🗃️ **EF Core Repository** | Entity Framework Core repository with DataContext | [Xpandables.Entities.EntityFramework](./System.Entities.EntityFramework/README.md) |
| 🛢️ **ADO.NET Data Access** | ADO.NET repository with SQL builders and connection management | [Xpandables.Data](./System.Data/README.md) |
| 🌐 **REST Client** | Type-safe, attribute-based HTTP client | [Xpandables.Rests](./System.Rests/README.md) |
| 📝 **Event Sourcing** | Complete event sourcing with W3C trace context support | [Xpandables.Events](./System.Events/README.md) |
| 🗄️ **Event Store** | ADO.NET event store with outbox/inbox pattern | [Xpandables.Events.Data](./System.Events.Data/README.md) |
| 🔄 **Async Paging** | Asynchronous enumerable extensions and pagination | [Xpandables.AsyncPaged](./System.AsyncPaged/README.md) |
| 🌐 **W3C Trace Context** | Distributed tracing with traceparent header support | [AspNetCore.Events](./AspNetCore.Events/README.md) |

---

## 🚀 Getting Started

### Prerequisites

- **.NET 10 SDK** or later
- **Visual Studio 2026 (or later)** or **JetBrains Rider 2025.3+** (recommended)
- Basic understanding of C# and async/await patterns

### Installation

Install the packages you need via NuGet Package Manager:

```bash
# Core operation result handling
dotnet add package Xpandables.Results

# Optional value handling
dotnet add package Xpandables.Optionals

# Mediator and pipeline support
dotnet add package Xpandables.Results.Tasks

# Pipeline decorators
dotnet add package Xpandables.Results.Pipelines

# Validation framework
dotnet add package Xpandables.Validation

# Repository abstractions
dotnet add package Xpandables.Entities

# EF Core repository implementation
dotnet add package Xpandables.Entities.EntityFramework

# ADO.NET data access
dotnet add package Xpandables.Data

# REST client
dotnet add package Xpandables.Rests

# Event sourcing
dotnet add package Xpandables.Events
dotnet add package Xpandables.Events.Data

# Async paging
dotnet add package Xpandables.AsyncPaged
dotnet add package Xpandables.AsyncPaged.Linq
dotnet add package Xpandables.AsyncPaged.Json

# ASP.NET Core integration
dotnet add package Xpandables.AspNetCore.Net
dotnet add package Xpandables.AspNetCore.AsyncPaged
dotnet add package Xpandables.AspNetCore.Events
dotnet add package Xpandables.AspNetCore.Results
dotnet add package Xpandables.AspNetCore.Composition
```

### Quick Example

```csharp
using System.Results;
using System.Results.Requests;
using System.Optionals;

// Define a request
public sealed record GetUserQuery(Guid UserId) : IRequest<User>;

// Handle the request
public sealed class GetUserHandler : IRequestHandler<GetUserQuery, User>
{
    private readonly IUserRepository _repository;
    
    public GetUserHandler(IUserRepository repository) 
        => _repository = repository;
    
    public async Task<Result<User>> HandleAsync(
        GetUserQuery request, 
        CancellationToken cancellationToken)
    {
        // Fetch user with Optional to handle null cases
        Optional<User> user = await _repository
            .FindByIdAsync(request.UserId, cancellationToken);
        
        return user
            .Bind(u => Result.Success(u).Build())
            .Empty(() => Result
                .NotFound<User>("userId", "User not found"));
    }
}
```

---

## 📚 Documentation

### Package Documentation

Each package has detailed documentation with examples and API references:

#### Foundation Packages
- 🔧 [**Xpandables.Primitives**](./System.Primitives/README.md) - Core primitives and utilities
- ✅ [**Xpandables.Results**](./System.Results/README.md) - Result pattern handling with request/handler pattern
- 🎁 [**Xpandables.Optionals**](./System.Optionals/README.md) - Null-safe optional value types

#### Application Layer
- 📡 [**Xpandables.Results.Tasks**](./System.Results.Tasks/README.md) - Mediator pattern and request dispatching
- 🔗 [**Xpandables.Results.Pipelines**](./System.Results.Pipelines/README.md) - Pipeline decorators for validation, transactions, events
- ✔️ [**Xpandables.Validation**](./System.Validation/README.md) - Specification pattern and rule validators
- 🧩 [**Xpandables.Composition**](./System.Composition/README.md) - MEF-based service composition

#### Data Access
- 💾 [**Xpandables.Entities**](./System.Entities/README.md) - Repository and Unit of Work abstractions
- 🗃️ [**Xpandables.Entities.EntityFramework**](./System.Entities.EntityFramework/README.md) - EF Core repository with DataContext
- 🛢️ [**Xpandables.Data**](./System.Data/README.md) - ADO.NET repository with SQL builders

#### Event Handling
- 📝 [**Xpandables.Events**](./System.Events/README.md) - Event sourcing and domain events
- 🗄️ [**Xpandables.Events.Data**](./System.Events.Data/README.md) - ADO.NET event store with outbox/inbox pattern

#### HTTP & REST
- 🌐 [**Xpandables.Rests**](./System.Rests/README.md) - Type-safe REST client with attribute-based routing

#### Async & Utilities
- 🔄 [**Xpandables.AsyncPaged**](./System.AsyncPaged/README.md) - Async paged collections
- 🔄 [**Xpandables.AsyncPaged.Linq**](./System.AsyncPaged.Linq/README.md) - LINQ extensions for async paging
- 📄 [**Xpandables.AsyncPaged.Json**](./System.AsyncPaged.Json/README.md) - JSON serialization for paged data

#### ASP.NET Core Integration
- 🌐 [**Xpandables.AspNetCore.Net**](./AspNetCore.Net/README.md) - ASP.NET Core minimal API with endpoint routing
- 📄 [**Xpandables.AspNetCore.AsyncPaged**](./AspNetCore.AsyncPaged/README.md) - Async paged response formatters
- 🌐 [**Xpandables.AspNetCore.Events**](./AspNetCore.Events/README.md) - W3C trace context middleware
- ✅ [**Xpandables.AspNetCore.Results**](./AspNetCore.Results/README.md) - Result type HTTP integrations
- 🔌 [**Xpandables.AspNetCore.Composition**](./AspNetCore.Composition/README.md) - MEF-based service composition

---

## 🏗️ Architecture

Xpandables.Net follows clean architecture principles with clear separation of concerns:

```
┌─────────────────────────────────────────┐
│         Presentation Layer              │
│  (AspNetCore.Net, AspNetCore.Events,    │
│   AspNetCore.AsyncPaged,                │
│   AspNetCore.Results)                   │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│         Application Layer               │
│  (Xpandables.Results, Xpandables.Results.Tasks, │
│   Xpandables.Results.Pipelines,         │
│   Xpandables.Composition)               │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│           Domain Layer                  │
│ (Xpandables.Events, Xpandables.Optionals,       │
│  Xpandables.Primitives, Xpandables.Validation,  │
│  Xpandables.AsyncPaged)                 │
└─────────────────────────────────────────┘
                  ↓
┌─────────────────────────────────────────┐
│       Infrastructure Layer              │
│  (Xpandables.Entities.EntityFramework,  │
│   Xpandables.Data, Xpandables.Events.   │
│   Data, Xpandables.Rests,               │
│   Xpandables.AsyncPaged.Linq)           │
└─────────────────────────────────────────┘
```

### Design Patterns Implemented

- 📂 **Repository Pattern** - Abstraction over data access
- 🔄 **Unit of Work** - Transaction management
- 📡 **Mediator Pattern** - Decoupled request handling
- 🎨 **Decorator Pattern** - Pipeline behaviors
- 📋 **Specification Pattern** - Business rule encapsulation
- 📝 **Event Sourcing** - Event-driven architecture
- 🔀 **CQRS** - Command Query Responsibility Segregation
- ✅ **Result Pattern** - Functional error handling

---

## 💎 Highlights

### 1. Operation Results - Railway Oriented Programming

```csharp
using System.Results;

public async Task<Result<Order>> CreateOrderAsync(CreateOrderRequest request)
{
    // Validate
    if (string.IsNullOrEmpty(request.CustomerId))
        return Result.Failure<Order>("customerId", "Customer ID is required");

    // Create order
    var order = new Order { CustomerId = request.CustomerId };
    await _repository.AddAsync(order);

    return Result.Created(order)
        .WithLocation($"/api/orders/{order.Id}");
}
```

### 2. Type-Safe REST Client

```csharp
using System.Rests;

[RestPost("/api/users")]
public sealed record CreateUserRequest(string Name, string Email) 
    : IRestRequest<User>, IRestString;

var response = await _restClient.SendAsync(
    new CreateUserRequest("John", "john@example.com"));
    
var user = response.Result;
```

### 3. Fluent Validation with Specifications

```csharp
using System.ComponentModel.DataAnnotations;

// Create specifications using factory methods
var nameSpec = Specification.IsNotNull<User, string>(u => u.Name);
var emailSpec = Specification.Contains<User>(u => u.Email, "@");
var ageSpec = Specification.GreaterThan<User, int>(u => u.Age, 18);

// Combine specifications
var validUser = Specification.All(nameSpec, emailSpec, ageSpec);

// Check if satisfied
if (validUser.IsSatisfiedBy(user))
{
    Console.WriteLine("User meets all criteria");
}

// Use in LINQ queries
var activeAdults = users.Where(validUser.Expression.Compile());
```

### 4. Event Sourcing with Aggregates

```csharp
using System.Events.Aggregates;

public sealed class OrderAggregate : Aggregate
{
    public string OrderNumber { get; private set; } = string.Empty;
    public decimal TotalAmount { get; private set; }

    public static OrderAggregate Create(string orderNumber, decimal amount)
    {
        var aggregate = new OrderAggregate();
        aggregate.AppendEvent(new OrderCreatedEvent
        {
            OrderNumber = orderNumber,
            Amount = amount
        });
        return aggregate;
    }

    public void AddItem(string productId, decimal price)
    {
        AppendEvent(new ItemAddedEvent { ProductId = productId, Price = price });
    }

    // Event handlers (called automatically)
    private void On(OrderCreatedEvent evt)
    {
        OrderNumber = evt.OrderNumber;
        TotalAmount = evt.Amount;
    }

    private void On(ItemAddedEvent evt)
    {
        TotalAmount += evt.Price;
    }
}

// Usage
var order = OrderAggregate.Create("ORD-001", 100m);
order.AddItem("PROD-1", 25m);
await _aggregateStore.SaveAsync(order);
```

### 5. W3C Trace Context for Distributed Tracing

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Register event context with W3C trace support
builder.Services.AddXEventContext();
builder.Services.AddXEventContextMiddleware();

var app = builder.Build();

// Middleware reads traceparent header (W3C format) and establishes EventContext
app.UseXEventContextMiddleware();

app.MapPost("/api/orders", async (
    CreateOrderRequest request,
    IEventContextAccessor context,
    CancellationToken ct) =>
{
    // CorrelationId is automatically populated from traceparent header
    // or Activity.Current.Id, or generated as GUID string
    var correlationId = context.Current.CorrelationId; // W3C trace ID string

    // Events inherit correlation/causation for distributed tracing
    var order = OrderAggregate.Create(request.OrderNumber, request.Amount);
    await orderStore.SaveAsync(order, ct);

    return Results.Created($"/api/orders/{order.StreamId}", order);
});

app.Run();
```

---

## 🧪 Testing

The library includes comprehensive unit tests demonstrating usage patterns:

```bash
# Run all tests
dotnet test

# Run specific test project
dotnet test Xpandables.Net.UnitTests
```

---

## 📦 All Packages

| Package | Description |
|---------|-------------|
| **Xpandables.Results** | Result pattern types with request/handler pattern |
| **Xpandables.Results.Tasks** | Mediator for dispatching requests to handlers |
| **Xpandables.Results.Pipelines** | Pipeline decorators (validation, transactions, events) |
| **Xpandables.Optionals** | Null-safe optional value handling |
| **Xpandables.Primitives** | Core primitives and utilities |
| **Xpandables.Validation** | Specification pattern and rule validators |
| **Xpandables.Composition** | MEF-based service composition |
| **Xpandables.Events** | Domain events and event sourcing with W3C trace IDs |
| **Xpandables.Events.Data** | ADO.NET event store with outbox/inbox pattern |
| **Xpandables.Entities** | Repository and Unit of Work abstractions |
| **Xpandables.Entities.EntityFramework** | EF Core repository with DataContext |
| **Xpandables.Data** | ADO.NET repository with SQL builders and connection management |
| **Xpandables.Rests** | Type-safe REST client |
| **Xpandables.AsyncPaged** | Async paged collections |
| **Xpandables.AsyncPaged.Linq** | LINQ extensions for async paging |
| **Xpandables.AsyncPaged.Json** | JSON serialization for paged data |
| **Xpandables.AspNetCore.Net** | ASP.NET Core minimal API integrations |
| **Xpandables.AspNetCore.AsyncPaged** | ASP.NET Core async paged response formatters |
| **Xpandables.AspNetCore.Events** | W3C trace context middleware for event correlation |
| **Xpandables.AspNetCore.Results** | ASP.NET Core result type integrations |
| **Xpandables.AspNetCore.Composition** | MEF-based ASP.NET Core service composition |

---

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request. For major changes, please open an issue first to discuss what you would like to change.

### Development Setup

1. Clone the repository
   ```bash
   git clone https://github.com/Francescolis/Xpandables.Net.git
   ```

2. Open in Visual Studio 2026 (or later) or Rider 2025.3+

3. Build the solution
   ```bash
   dotnet build
   ```

4. Run tests
   ```bash
   dotnet test
   ```

---

## 📄 License

This project is licensed under the **Apache License 2.0** - see the [LICENSE](LICENSE) file for details.

```
Copyright © Kamersoft 2025
Licensed under the Apache License, Version 2.0
```

---

## 👤 Author

**Francescolis**
- GitHub: [@Francescolis](https://github.com/Francescolis)
- Company: Kamersoft

---

## 💬 Support

If you find this library useful, please consider:
- ⭐ Starring the repository
- 🐛 Reporting issues
- 💡 Suggesting new features
- 📝 Improving documentation

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>

