# Breaking changes

## 10.1.0

Xpandables.Net and Xpandables.Generators 10.1.0 (System.Net review), then Xpandables.AsyncPaged 10.1.0
(System.AsyncPaged review), then Xpandables.Handlers 10.1.0 (System.Handlers review), then Xpandables.Data 10.1.0 (System.Data review, parts
D1, D2 and D3a): each library's entries
follow the previous one's and their titles name the package they change. Other libraries of the repository that depend on a changed API are listed in
[docs/superpowers/pending-adjustments.md](docs/superpowers/pending-adjustments.md).

### `Optional<T>` holding `null` is empty

| Before | After |
|---|---|
| `Optional.Some<string?>(null).IsEmpty == false`, yet its `Value` threw and `GetValueOrDefault(x)` returned `x` | `Optional.Some<string?>(null).IsEmpty == true` |
| `Map`, `Bind`, `Empty(Func<T>)` and their `Async` forms returning `null` gave a non-empty optional | they give an empty optional |
| `FirstOrEmpty()` / `FirstOrEmptyAsync()` whose first match is `null` gave a non-empty optional | an empty optional |

`Optional.Some(0)` and other value-type defaults are unchanged: not empty.

**Why.** `IsNotEmpty` is annotated `[MemberNotNullWhen(true, nameof(Value))]`: the compiler promises callers a
non-null `Value` whenever the optional is not empty. An optional holding `null` broke that promise and was
unusable in practice (`IsNotEmpty` true, `Value` throwing). The implicit conversion from `T` and the JSON
converter already turned `null` into an empty optional; every construction path now does.

**Migration.** Code that used `Some(null)` to mean "present but null" must represent that state explicitly (a
sentinel value or a dedicated type). Checks written as `IsNotEmpty && Value is not null` can drop the null test.

### `TextCryptography` derives keys with 600 000 PBKDF2 iterations

| Before | After |
|---|---|
| PBKDF2-HMAC-SHA256 with 100 000 iterations | 600 000 iterations |
| `AreEqual` compared with `==`, stopping at the first difference | `AreEqual` compares the cipher-text with `CryptographicOperations.FixedTimeEquals` |

Signatures are unchanged, but a value produced by `Encrypt` in 10.0.x is **not** readable by 10.1.0: `Decrypt`
fails (typically `CryptographicException`, padding is invalid) and `AreEqual` returns `false`.

**Why.** 600 000 iterations is the OWASP recommendation for PBKDF2-HMAC-SHA256; 100 000 was a sixth of it. The
early-exit comparison in `AreEqual` leaked, through its timing, how much of a guessed value matched.

**Migration.** Before upgrading, decrypt stored values with 10.0.x (`TextCryptography.Decrypt`) and re-encrypt
them with 10.1.0; or, for values only ever checked with `AreEqual` (passwords), re-encrypt at the next successful
check made with 10.0.x. There is no compatibility switch.

### `ObjectExtensions.ChangeTypeNullable` removed

| Before | After |
|---|---|
| `obj.ChangeTypeNullable(typeof(T), provider)` | removed |
| `obj.ChangeTypeNullable<T>(provider)` | removed |

**Why.** The method was a general-purpose conversion engine (`TypeDescriptor`, `MakeGenericType`, reflection over
`ImmutableArray`/`ImmutableList`, reflection-based JSON) marked `RequiresUnreferencedCode` and `RequiresDynamicCode`.
It cannot be made Native AOT safe, and every caller in the solution had already moved to a typed conversion.

**Migration.** Convert with the typed API that matches the source: `int.Parse(s, CultureInfo.InvariantCulture)`,
`Guid.Parse`, `Enum.Parse<TEnum>(s, ignoreCase: true)`, `DateOnly.Parse`, `Convert.ChangeType(value, typeof(T),
provider)` for primitives, or `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` for JSON payloads.

### `StaticConfiguration` removed; configuration and caching packages no longer referenced

| Before | After |
|---|---|
| `System.DependencyInjection.StaticConfiguration.Configuration` | removed |
| Xpandables.Net depends on `Microsoft.Extensions.Configuration`, `.Configuration.Json`, `.Configuration.EnvironmentVariables`, `.Caching.Abstractions` | Xpandables.Net depends on `Microsoft.Extensions.Configuration.Abstractions` only |

**Why.** `StaticConfiguration` built a process-wide `IConfiguration` from `appsettings*.json` and environment
variables behind a static property: hidden global state, a duplicate of what the host already builds, and the only
reason the library pulled the JSON and environment-variable configuration providers. The caching package was not
used at all.

**Migration.** Inject `IConfiguration` (registered by the generic host / `WebApplication`) instead of reading
`StaticConfiguration.Configuration`. Outside a host, build it yourself:
`new ConfigurationBuilder().AddJsonFile("appsettings.json", optional: true).AddEnvironmentVariables().Build()` after
adding `Microsoft.Extensions.Configuration.Json` and `Microsoft.Extensions.Configuration.EnvironmentVariables`.
A project that used those providers or `Microsoft.Extensions.Caching.Abstractions` only through Xpandables.Net must
now reference the packages directly.

### Open-generic `XTryDecorate` overloads removed

| Before | After |
|---|---|
| `services.XTryDecorate<TService, TDecorator, TMarker>()` | removed |
| `services.XTryDecorate(Type serviceType, Type decoratorType, Type markerType)` | removed |

The `Type`-based and `Func`-based overloads (`XTryDecorate<TService, TDecorator>()`, `XTryDecorate(Type, Type)`,
`XTryDecorate<TService>(Func<...>)`, `XTryDecorate(Type, Func<...>)`) are unchanged.

**Why.** Decorating every closed registration of an open generic whose type arguments implement a marker interface
requires `Type.MakeGenericType` at run time, which is not Native AOT compatible, and nothing in the solution used it.

**Migration.** Decorate each closed service type explicitly, e.g.
`services.XTryDecorate<IHandler<CreateOrder>, LoggingHandler<CreateOrder>>()`, or register the decorator in the
source generator that produces the handler registrations.

### `QueryableEmpty<T>`, `IsTooManyRequestsOfficial` and `ResultException` serialization members removed

| Before | After |
|---|---|
| `new QueryableEmpty<T>()` | `Array.Empty<T>().AsQueryable()` |
| `statusCode.IsTooManyRequestsOfficial` | `statusCode.IsTooManyRequests` |
| `ResultException.GetObjectData(SerializationInfo, StreamingContext)` override and serialization constructor | removed |

**Why.** `QueryableEmpty<T>` re-implemented what `Enumerable`/`Queryable` already provide.
`IsTooManyRequestsOfficial` was an exact duplicate of `IsTooManyRequests`. The serialization members supported
`BinaryFormatter`, which is removed from .NET, and `Exception.GetObjectData` is obsolete (SYSLIB0051).

**Migration.** Use the replacements in the table. A `ResultException` is no longer round-tripped through legacy
`ISerializable` serialization; serialize its `Result` with `ResultJsonContext` instead.

### Types and helpers duplicating the BCL removed

| Before | After |
|---|---|
| `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` | nothing: System.Text.Json serializes `DateOnly`/`TimeOnly` (and their nullable forms) natively as ISO 8601 |
| `json.DeserializeAnonymousType(sample, options)` | `JsonSerializer.Deserialize(json, MyContext.Default.MyType)` with a named type in a `JsonSerializerContext` |

**Why.** The converters re-implement what .NET 10 ships (System.Text.Json's native `DateOnly`/`TimeOnly`
support). `DeserializeAnonymousType` required `RequiresUnreferencedCode` and
`RequiresDynamicCode`: an anonymous type cannot have source-generated JSON metadata, so it can never be AOT safe.

**Migration.** Remove the converter registrations (a value written by the removed converters in a non-ISO culture
format must be migrated to ISO 8601 `yyyy-MM-dd` / `HH:mm:ss.fffffff`). Replace `DeserializeAnonymousType` as shown
in the table.

### HTTP status ⇄ exception mapping rewritten

`HttpStatusCode.GetException(message)` now returns a specific exception only where its meaning matches, and an
`HttpRequestException` carrying the code otherwise:

| Status | Before | After |
|---|---|---|
| 401 | `UnauthorizedAccessException` | `AuthenticationException` |
| 403 | `SecurityException` | `UnauthorizedAccessException` |
| 422 | `DataException` | `InvalidDataException` |
| 400, 404, 405, 408, 500, 501 | `ArgumentException`, `KeyNotFoundException`, `NotSupportedException`, `TimeoutException`, `InvalidOperationException`, `NotImplementedException` | unchanged |
| every other code (e.g. 402, 407, 409, 411, 412, 413, 414, 416, 423, 429, 502, 503, 504, 507, 511, and 1xx-3xx) | `InvalidOperationException` (402, 406, 410, 415, 417, 424, 428, 429, 431, 451, 503, 505, 506, 508, 510, and any unlisted code), `AuthenticationException` (407, 511), `IOException` (409), `ArgumentException` (411), `VersionNotFoundException` (412), `InvalidDataException` (413), `UriFormatException` (414), `ArgumentOutOfRangeException` (416), `SynchronizationLockException` (423), `WebException` (502), `TimeoutException` (504), `InsufficientMemoryException` (507) | `HttpRequestException` with `StatusCode` set to the code |

`exception.GetHttpStatusCode()` changes for:

| Exception | Before | After |
|---|---|---|
| `HttpRequestException` with a `StatusCode` | 500 | its `StatusCode` |
| `UnauthorizedAccessException` | 401 | 403 |
| `IOException` (other than `FileNotFoundException`/`DirectoryNotFoundException`), `DuplicateNameException` | 409 | 500 |
| `VersionNotFoundException` | 412 | 500 |
| `SynchronizationLockException` | 423 | 500 |
| `WebException` | 502 | 500 |
| `InvalidProgramException` | 503 | 500 |
| `OperationCanceledException` / `TaskCanceledException` | 504 | 504 when `InnerException` is a `TimeoutException` (e.g. `HttpClient` timeout), otherwise 499 (non-standard "client closed request") |

**Why.** The old tables mapped by loose analogy (401 → "unauthorized access", 409 → I/O error, 502 → `WebException`),
so a status code did not survive a round trip. `code.GetException(msg).GetHttpStatusCode() == code` now holds for
every defined 4xx and 5xx code, and `UnauthorizedAccessException` means "authenticated but not allowed" (403) while
`AuthenticationException` means "not authenticated" (401).

**Migration.** Throw `AuthenticationException` where a 401 is intended and `UnauthorizedAccessException` for 403.
Code that caught the old exception types returned by `GetException` for unmapped codes must catch
`HttpRequestException` and read `StatusCode`. Callers that treated cancellation as 504 must handle 499.

### `ElementCollection` is a thread-safe sealed class; `ConcurrentElementCollection` removed

| Before | After |
|---|---|
| `public readonly record struct ElementCollection` | `public sealed class ElementCollection : IReadOnlyCollection<ElementEntry>, IEquatable<ElementCollection>` |
| `ElementCollection.Empty` | `[]` (a new instance each time) |
| `default(ElementCollection)` / an unassigned field behaved as an empty collection | `null`; initialise with `[]` |
| `ElementCollection?` was `Nullable<ElementCollection>` (`.HasValue`, `.Value`) | nullable reference (`is not null`) |
| `ReadOnlyDictionary<string, StringValues> d = collection;` (implicit conversion) | `collection.ToReadOnlyDictionary()` |
| `collection with { }` | `collection.Copy()` |
| `ConcurrentElementCollection` | `ElementCollection` |
| `ConcurrentElementCollection.TryGetValue(key, out entry)` / `TryGetValue(key)` | `ElementCollection.TryGetEntry(key, out entry)` / `TryGetEntry(key)` |
| `ConcurrentElementCollection.ToElementCollection()` | `ElementCollection.Copy()` |
| `GetHashCode()` depended on entry order | XOR of the case-insensitive key hashes (agrees with the order-independent `Equals`) |
| `FromDictionary` appended keys without validation or merging | goes through `Add`: keys differing only in case are merged, a null/empty key throws `ArgumentException` |
| `Merge(default)`, operators on `default` operands: no-op | `Merge(null)`, `Subtract(null, …)`, operators with a `null` collection operand throw `ArgumentNullException` |

**Why.** A struct wrapping a `List` and a `Dictionary` had reference semantics disguised as value semantics: copies
shared state, `Empty` was one shared mutable instance (`Empty.Add(...)`, or `[] + entry` through `Copy()`, leaked
into every later use of `Empty`), `default(ElementCollection).Add` threw `NullReferenceException`, and concurrent
writes corrupted the index, so a second, divergent `ConcurrentElementCollection` existed. The class locks every read
and write and enumerates over an immutable snapshot, so enumerating during a write never throws "collection was
modified". JSON reading also works again: entries were read through the source-generated `ElementEntryContext`,
which cannot instantiate `StringValues`, so every deserialization threw `NotSupportedException`.

**Migration.** Replace `ElementCollection.Empty` and `default(ElementCollection)` with `[]`, the implicit dictionary
conversion with `ToReadOnlyDictionary()`, `with { }` with `Copy()`, and `ConcurrentElementCollection` with
`ElementCollection` (renamed members above). `==` and `!=` still compare content. Do not use an `ElementCollection` as
a dictionary key or a `HashSet` element: it is mutable and its hash changes with its keys. A JSON `null` still reads
as an empty collection; the JSON format is unchanged.

### `CacheTypeResolver` takes its name → type map; assembly scanning removed

| Before | After |
|---|---|
| `new CacheTypeResolver()` reading a process-wide static registry | `new CacheTypeResolver(IReadOnlyDictionary<string, Type> types)` — immutable, per instance, `StringComparer.Ordinal` |
| `CacheTypeResolver.RegisterAssemblies(assemblies)` | `[CacheType]` on each type + `services.AddXCacheTypesGenerated()` (Xpandables.Generators) |
| `CacheTypeResolver.RegisterAssemblies(predicate, assemblies)` | same |
| `CacheTypeResolver.RegisterAssemblies(predicate, nameSelector, assemblies)` | `[CacheType("name")]` + `services.AddXCacheTypesGenerated()` |
| `services.AddXCacheTypeResolver()` | `services.AddXCacheTypesGenerated()`, or `services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(map))` |
| `services.AddXCacheTypeResolver(assemblies)` / `AddXCacheTypeResolver(predicate, assemblies)` | same as above |
| — | new `CacheTypeAttribute(string? name = null)` (classes and structs, not inherited) |

`AddXCacheTypeResolver<TCacheTypeResolver>()` and `AddXCacheTypeResolver(Type)`, which register a custom resolver,
are unchanged.

**Why.** Scanning assemblies with `Assembly.GetTypes()` requires unreferenced code and cannot work under trimming or
Native AOT, and a static registry shared by every instance made resolution depend on registration order and on
whatever another component had registered. The generator builds the map at compile time and reports two types
sharing a name (`XCT001`) or an empty name (`XCT002`) as build errors instead of startup exceptions.

**Migration.** Reference `Xpandables.Generators` (`PrivateAssets="all"`), mark each type resolved by name with
`[CacheType]` (registered under `Type.Name`, as `RegisterAssemblies` did) or `[CacheType("stable-name")]`, and replace
the `RegisterAssemblies` / `AddXCacheTypeResolver()` calls with `services.AddXCacheTypesGenerated()`. Concrete
`System.Events.IEvent` implementations are picked up without the attribute (name from `[EventName]`, else
`Type.Name`). Without the generator, register the map yourself:
`services.AddSingleton<ICacheTypeResolver>(new CacheTypeResolver(new Dictionary<string, Type> { ["Order"] = typeof(Order) }))`.
`services.AddXCacheTypeResolver<CacheTypeResolver>()` does not work: the container cannot supply the map.

### MEF service exports and reflection-based `AddXServices` removed

| Before | After |
|---|---|
| `IAddServiceExport` / `AddServiceExport` + `[Export(typeof(IAddServiceExport))]` | `IAddService` / `AddService` (namespace `System.Composition`, no attribute) |
| `services.AddXServiceExports(configuration)` | `services.AddXServicesGenerated(configuration)` |
| `services.AddXServiceExports(configuration, options => ...)` | `services.AddXServicesGenerated(configuration)` |
| `services.AddXServices(configuration, assemblies)` | `services.AddXServicesGenerated(configuration)` or `services.AddXServicesGenerated()` |
| `ExportOptions`, `ServiceExportExtensions.ApplyServiceExports<T>` / `ApplyServiceExportsAsync<T>`, `EmptyCatalog`, `RecursiveDirectoryCatalog` | — |
| package dependency `System.ComponentModel.Composition` | — |

**Why.** MEF loads assemblies from a directory at run time and composes them by reflection
(`RequiresUnreferencedCode`, `RequiresDynamicCode`, `RequiresAssemblyFiles`); `AddXServices` scanned assemblies with
`GetTypes()` and `Activator.CreateInstance`. Neither can run under trimming or Native AOT. The
`Xpandables.Generators` source generator finds the concrete `IAddService` implementations of the application and of
its references at compile time and emits direct `new T().AddServices(...)` calls.

**Migration.** Reference `Xpandables.Generators` (`PrivateAssets="all"`). Change `IAddServiceExport` /
`AddServiceExport` implementations to `IAddService` / `AddService` and remove `[Export]`; the class must be concrete,
non-generic and have an accessible parameterless constructor (otherwise the generator reports warning `XSR001` and
skips it). Replace the calls with `services.AddXServicesGenerated(configuration)`, which calls
`AddServices(services, configuration)` on each implementation, or `services.AddXServicesGenerated()`, which calls
`AddServices(services)`. Plugins dropped into a folder at run time are no longer discovered: reference them at build
time.

### `Optional<T>` no longer converts implicitly to `T`

| Before | After |
|---|---|
| `int value = optional;` | `int value = (int)optional;` or `optional.Value` |

**Why.** The conversion reads `Value`, which throws `InvalidOperationException` when the optional is empty. An implicit
conversion must not throw: hidden in an assignment or an argument, it turned an empty optional into an exception with
no visible call site.

**Migration.** Add an explicit cast where the value is known to be present, or use `Value`, `GetValueOrDefault(...)` or
an `IsNotEmpty` check.

### `Optional` is a static class

| Before | After |
|---|---|
| `public readonly record struct Optional` | `public static class Optional` |

**Why.** The type only carries the factories `Optional.Some<T>(value)` and `Optional.Empty<T>()`. As a record struct it
could be instantiated (`new Optional()`, `default(Optional)`) and compared, which meant nothing.

**Migration.** Calls to `Optional.Some(...)` and `Optional.Empty<T>()` are unchanged. Remove any `new Optional()`,
`default(Optional)` or variable typed `Optional`.

### Comparison operators between `Optional<T>` and `T` removed

| Before | After |
|---|---|
| `operator <(Optional<T>, T)`, `<=`, `>`, `>=` | removed; the `(Optional<T>, Optional<T>)` operators, `IComparable<Optional<T>>` and `IComparable<T>` remain |

**Why.** They duplicated the `(Optional<T>, Optional<T>)` operators: through the implicit `T` → `Optional<T>`
conversion, `optional < 5` binds to those with the same result (`CompareTo(T)` and `CompareTo(Optional<T>)` agree for
every value, `null` included).

**Migration.** Recompile. Source using `<`, `<=`, `>`, `>=` between an `Optional<T>` and a `T` still compiles when
`T` is a class or a value type — it now binds to the `(Optional<T>, Optional<T>)` operator through the implicit
`T` → `Optional<T>` conversion, with the same result. It does **not** recompile when `T` is an interface: the
implicit conversion does not apply to an interface-typed operand, so the comparison fails with `CS0019`. Replace
it with `optional.CompareTo(value)` or `optional.CompareTo(Optional.Some(value))`.

### `Optional<T>` honours the comparer passed to `IStructuralComparable.CompareTo`

| Before | After |
|---|---|
| `comparer` ignored, values compared with `Comparer<T>.Default`; `null` comparer accepted | values compared with `comparer`; `null` comparer throws `ArgumentNullException` |

**Why.** `IStructuralComparable.CompareTo(object, IComparer)` exists to let the caller choose the comparison; ignoring
the argument broke that contract. Empty-ordering is unchanged (empty sorts before any value).

**Migration.** Pass the comparer you mean; `Comparer<T>.Default` reproduces the previous ordering.

### `ElementEntry` no longer converts implicitly to `string`

| Before | After |
|---|---|
| `string text = entry;` | `string text = entry.ToString();` (or `$"{entry}"`) |
| `string value = collection["X"]!;` (silently produced `"X: value"`) | `string? value = collection["X"]?.Values;` |

**Why.** The conversion returned the display text `"key: v1,v2"`, not the value. An assignment that looks like reading
a value compiled into formatting the whole entry; a lossy, surprising conversion has to be spelled out.

**Migration.** Call `ToString()` where the `"key: values"` text was wanted; read `entry.Values` (a `StringValues`,
convertible to `string`) where the value was wanted.

### `TextCryptography.Decrypt` on an empty cipher text throws `CryptographicException` instead of returning `""`

| Before | After |
|---|---|
| `Decrypt` with `Value = ""` returned `""` | `Decrypt` with `Value = ""` throws `CryptographicException` ("Padding is invalid and cannot be removed.") |

**Why.** `EncryptInternal`/`DecryptInternal` now call the one-shot `Aes.EncryptCbc`/`DecryptCbc` APIs instead of
writing through a `CryptoStream`. Valid PKCS7-CBC cipher text is never empty (it is always a positive multiple of
the block size), so `DecryptCbc` rejects an empty input at the padding check. `CryptographicException` is not one
of the exception types `TextCryptography` wraps in `InvalidOperationException`, so it now surfaces unwrapped — the
same as it already did for other malformed cipher text (e.g. wrong key, corrupted bytes).

**Migration.** Treat an empty `EncryptedValue.Value` as invalid input; catch `CryptographicException` where a
tampered or truncated cipher text must be handled, same as for any other decrypt failure.

### `ElementEntryJsonConverter` writes `values` as an array; an entry without values throws `JsonException`

| Before | After |
|---|---|
| `ElementEntryJsonConverter` wrote a single-value entry as `{"key":"k","values":"v"}` | `{"key":"k","values":["v"]}` |
| Reading `{"key":"k","values":[]}` or `{"key":"k"}` threw `ArgumentOutOfRangeException` | throws `JsonException` |
| `ElementEntryContext.Default.ElementEntry` / `ElementCollectionContext.Default.ElementEntry` threw `NotSupportedException` on read | they read and write through `ElementEntryJsonConverter` |
| `ElementEntryContext.Default.ElementEntryJsonConverterFactory`, a stray `JsonTypeInfo` of the converter factory | removed: the context no longer declares `[JsonSerializable(typeof(ElementEntryJsonConverterFactory))]` |

**Why.** `ElementEntry` now declares `[JsonConverter(typeof(ElementEntryJsonConverter))]` so the public
source-generated contexts can read it. Writing through those contexts always produced an array, and so does
`ElementCollection`; the converter now matches, so an entry has one JSON shape whichever path writes it. A JSON
payload that cannot form an entry is a JSON error, not an argument error.

**Migration.** Readers of this library's output need no change: the reader still accepts a single string. A
consumer that parsed `values` as a string for single-value entries must accept an array. Catch `JsonException`
(not `ArgumentOutOfRangeException`) around deserialization of untrusted entries.

### `ToResult(Exception)` no longer puts the exception message in `Title`

| Before | After |
|---|---|
| `DOTNET_ENVIRONMENT` / `ASPNETCORE_ENVIRONMENT` unset or `Development` → `Title` = `exception.Message` | No environment variable is read: `Title` = `reason`, else the status code's generic title |

**Why.** Defaulting to Development leaked exception messages to HTTP clients of every host that did not set the
variable, which is the usual case in production; a library cannot know who reads the result (AspNetCore.Net A2 made
the caller decide).

**Migration.** Pass the message where its audience may see it: `exception.ToResult(reason: exception.Message)`.
Xpandables.AspNetCore.Net does so in development (the host's `IWebHostEnvironment`).

### `ThrowInvalidOperationException` no longer wraps cancellation

| Before | After |
|---|---|
| A cancelled task, or a `Func<T>` throwing `OperationCanceledException`, surfaced as `InvalidOperationException` | `OperationCanceledException` / `TaskCanceledException` propagates unwrapped |

**Why.** Cancellation is not a failure. Wrapping it hid it from `catch (OperationCanceledException)` handlers and
from ASP.NET Core's request-aborted handling, which then reported a cancelled request as an error.

**Migration.** Code that caught `InvalidOperationException` to handle cancellation must catch
`OperationCanceledException`.

### `MimeTypes` matches extensions case-insensitively

| Before | After |
|---|---|
| `MimeTypes.GetMimeType("REPORT.PDF")` → `null` (only the exact-case `.pdf` matched) | → `"application/pdf"` |
| `MimeTypes.Mappings[".JSON"]` threw `KeyNotFoundException`; `Mappings.ContainsKey(".JSON")` was `false` | → `"application/json"`; `true` |
| `MimeTypes.Mappings.Comparer` was `EqualityComparer<string>.Default` (ordinal, case-sensitive) | `StringComparer.OrdinalIgnoreCase` |

Results for lower-case extensions, unknown extensions and paths without an extension are unchanged.

**Why.** The table was always declared with `StringComparer.OrdinalIgnoreCase` and is taken from ASP.NET Core's
case-insensitive `FileExtensionContentTypeProvider`, but `ToFrozenDictionary()` was called without a comparer and
silently dropped it, so `photo.JPG` had no MIME type.

**Migration.** Code that relied on `null` for an upper- or mixed-case extension now receives the MIME type; normalise
or check the extension yourself if such files must stay unrecognised. Code that enumerates `Mappings` or reads
`Mappings.Comparer` sees the same 381 entries with a case-insensitive comparer.

### `Optional<T>` converters are generated, not built by reflection (Xpandables.Net)

`OptionalJsonConverterFactory` used to build `OptionalJsonConverter<T>` for any `T` outside twelve built-in value types
with `MakeGenericType` and `Activator.CreateInstance`, behind a suppressed AOT warning. It now takes the converter from
`OptionalJsonConverters`, which Xpandables.Generators fills from a module initializer in every assembly that names an
`Optional<T>`; an unregistered `T` throws `NotSupportedException` naming the fix.

**Why.** The reflection path could fail under Native AOT for value types, so the same application behaved differently
depending on how it was published.

**Migration.** None for an `Optional<T>` named in a project that references Xpandables.Net. An `Optional<T>` never named
closed — a member `Optional<T>` of a generic type serialized as `Page<Money>` — or a `T` reported as `XOJ001` is
registered with `OptionalJsonConverters.Register<T>()` at startup (or named once, for example in a
`[JsonSerializable(typeof(Optional<Money>))]`).

### `DefaultJsonSerializerContext` requires a type-info resolver (Xpandables.Net)

The constructor throws `InvalidOperationException` when its `JsonSerializerOptions` have no `TypeInfoResolver`.

**Why.** Without one, System.Text.Json fell back to reflection under JIT and threw under Native AOT.

**Migration.** Add a source-generated context to the options: `options.TypeInfoResolverChain.Add(AppJsonContext.Default)`,
plus `ResultJsonContext.Default`, `OptionalJsonContext.Default`, `ElementCollectionContext.Default` or
`ElementEntryContext.Default` for the library types you serialize. To keep reflection-based JSON, set
`TypeInfoResolver = new DefaultJsonTypeInfoResolver()` explicitly.

### Xpandables.Net depends on Xpandables.Generators (Xpandables.Net)

The package now brings Xpandables.Generators, so `AddXServicesGenerated`, `AddXCacheTypesGenerated` and the
`Optional<T>` converter registrations are generated in every project that references Xpandables.Net. The service and
cache-type entry points are emitted in every application, and in a library only when it declares something to register:
an empty entry point in a library and another in its `InternalsVisibleTo` test project made the call ambiguous.

**Migration.** Remove a `Xpandables.Generators` package reference added by hand for Xpandables.Net.

### `AsyncPagedEnumerable<T>.WithStrategy` view disposal disposes the shared source

| Before | After |
|---|---|
| `Create(source).WithStrategy(x)` returned a view backed by its *own*, separately materializing copy of the pagination state; disposing that view left the original instance not marked disposed (the shared source was disposed by each), and vice versa | The view shares the source, the computed pagination and the lifetime of the instance it was created from; disposing either one disposes the shared source once |
| Getting the pagination of `original` after disposing only `view` (or the reverse) succeeded | throws `ObjectDisposedException` |
| `original.DisposeAsync()` and `view.DisposeAsync()` (or `Dispose()`) called concurrently each ran their own, independent release | Only the first call releases the source. A concurrent `DisposeAsync()` call now awaits that same release and observes its outcome - including any exception it throws - instead of racing it with a second, independent release; a concurrent synchronous `Dispose()` call still just returns immediately without waiting, as it always did, but no longer starts that second release either. A call made after the release has already ended, through either method, is always a no-op (even if that release failed), matching plain `Dispose()`/`DisposeAsync()` idempotency |

**Why.** The old `WithStrategy` created an independent `AsyncPagedEnumerable<T>` that captured the same
`IAsyncEnumerable<T>` source but materialized it into its *own* private field: `GetPaginationAsync` on the view and
on the original each triggered a full enumeration, so a single-pass source (an HTTP response stream, a `PipeReader`)
was consumed twice and the second pass threw or returned nothing. Sharing one lifetime is also what makes disposing
"the right one" unnecessary to track: any of them releases the source for all of them. Sharing the disposal itself,
not just the source, is what stops a concurrent `DisposeAsync()` call from racing the first one's release instead
of joining it.

**Migration.** Dispose a `WithStrategy` view or its original only once every other view/instance derived from the
same source is done being used; do not keep using one after disposing another. Code that disposed a view early on
purpose to release the source while keeping the original around must instead dispose the original (or the view)
once, after every derived instance's last use.

### Enumerating a factory-less source while its pagination is pending now waits for it

| Before | After |
|---|---|
| Calling `GetPaginationAsync()` on a source created without a pagination factory, then enumerating before that call completed, started a *second*, concurrent enumeration of the source | The enumeration waits for the in-flight materialization and yields the already-materialized items; the source is enumerated once in total |

**Why.** The pagination of a factory-less `IAsyncEnumerable<T>` source is computed by materializing it
(`ToListAsync`); the old code read and wrote an unsynchronized field for the materialized items, so an enumeration
that started before that field was set fell through to enumerating the raw source again. For a single-pass source
this either threw or produced no items on the second pass; for a re-enumerable source it silently ran the sequence
(and any side effects it had) twice.

**Migration.** None for a well-behaved `IAsyncEnumerable<T>` (idempotent, re-enumerable): the observable items and
pagination are unchanged, only the extra enumeration is gone. Code that relied on the source being enumerated twice
in this specific interleaving (an unusual thing to depend on) must trigger that second pass itself, e.g. by calling
`GetAsyncEnumerator` again after `GetPaginationAsync` completes.

### `AsyncPagedEnumerable.Create(query, null)` is ambiguous

| Before | After |
|---|---|
| `AsyncPagedEnumerable.Create(query, null)` and `Create(query, null, null)` bound `Create(IQueryable<T>, CursorOptions<T>?, Func<CancellationToken, ValueTask<Pagination>>?, PaginationStrategy)` | error CS0121: ambiguous with the new `Create(IQueryable<T>, Func<IQueryable<T>, CancellationToken, ValueTask<long>>, CursorOptions<T>?, PaginationStrategy)` |

Calls without a literal `null` second argument — `Create(query)`, `Create(query, cursorOptions)`,
`Create(query, cursorOptions: null)`, `Create(query, paginationFactory: f)` — bind as before. Compiled binaries
are not affected.

**Why.** Without a pagination factory the total count is the synchronous `LongCount()` of the query, which blocks
the calling thread on a database provider. The new overload takes an asynchronous count delegate (for example EF
Core's `LongCountAsync`). A literal `null` converts to both `CursorOptions<T>?` and that delegate, so the compiler
cannot choose.

**Migration.** Drop the argument (`Create(query)`) or name it (`Create(query, cursorOptions: null)`).

### The `Stream` overloads of `JsonSerializer.DeserializeAsyncPagedEnumerable` return an owning wrapper

| Before | After |
|---|---|
| The returned `IAsyncPagedEnumerable<T?>`'s runtime type was `AsyncPagedEnumerable<T?>`; casting to it succeeded | The runtime type is an internal wrapper that owns the stream; casting to `AsyncPagedEnumerable<T?>` throws `InvalidCastException` |
| The caller was expected to dispose the `Stream` itself; disposing the returned sequence did not release it unless enumeration had already run to the end | Disposing the returned sequence always releases the stream (see CHANGELOG.md); disposing the `Stream` directly as well is safe once no read against it is in progress, but unsafe while one still is |

The `PipeReader` overloads are unaffected: they never owned their reader and still return
`AsyncPagedEnumerable<T?>` directly.

**Why.** The `Stream` overloads create their own `PipeReader` over the stream, so - unlike the `PipeReader`
overloads, which read a reader the caller supplied and still owns - they are the stream's only owner. Wrapping
the result so disposing it also completes that `PipeReader` is what makes disposing the returned sequence
release the stream even when its items are never enumerated (see CHANGELOG.md); the wrapper has no public type
of its own, so the concrete type behind `IAsyncPagedEnumerable<T?>` changed.

**Migration.** Depend only on `IAsyncPagedEnumerable<T?>`; drop any cast to `AsyncPagedEnumerable<T?>` on a
sequence obtained from a `Stream` overload. Dispose the returned sequence (a `using`/`await using` declaration,
or a synchronous `Dispose()` where only that is available) instead of disposing the `Stream` yourself; the
sequence now owns the stream and disposing it is what releases it.

### `JsonSerializer.SerializeAsyncPaged` now flushes the pipe on every `FlushStrategy` batch

| Before | After |
|---|---|
| Each `FlushStrategy` batch (200/100/50/25 items, or 32 KB pending) called only `Utf8JsonWriter.FlushAsync`, which advances the `PipeWriter` but does not make the bytes readable; the whole payload stayed buffered until the final flush | Each batch also calls `PipeWriter.FlushAsync`, so its bytes reach the underlying stream, socket, or HTTP response as soon as the batch is written |

**Why.** `Utf8JsonWriter.FlushAsync` over a `PipeWriter` only calls `Advance`; nothing becomes observable to a
reader on the other end of the pipe until `PipeWriter.FlushAsync` runs. The batch cadence `FlushStrategy` computes
is meant to be observable by streaming clients (progressive rendering, chunked HTTP responses); without this fix it
never was, and the entire serialized payload was held in memory until the last item.

**Migration.** None for callers of the public serialization APIs; the wire format and `FlushStrategy` cadence are
unchanged. A caller composing directly on the underlying `PipeWriter`/stream now sees data arrive in batches
instead of all at once at the end, and a failure partway through a stream-based host (for example
`AspNetCore.AsyncPaged`) can leave a response already started; see `docs/superpowers/pending-adjustments.md`.
Each batch flush also inspects its `FlushResult`, so a reader that completes or cancels mid-stream (a
disconnected client) now stops the serialization from enumerating the rest of the source instead of running it
to completion against a pipe nobody reads.

### `AsyncPagedEnumerable<T>.Dispose()` releases its source through `DisposeAsync()`

| Before | After |
|---|---|
| A synchronous `Dispose()` released the source only through `IDisposable.Dispose()`; an `IAsyncDisposable`-only source was left undisposed | `Dispose()` releases the source (and a wrapped sequence after it) the way `DisposeAsync()` does: through `DisposeAsync()` when it is `IAsyncDisposable`, otherwise `Dispose()`. It starts that disposal and returns without waiting for it; the rest of the release runs once it ends, and a concurrent `DisposeAsync()` call completes only then. `Dispose()` throws a release failure only when the whole release completes synchronously; otherwise the failure is recorded on the shared disposal and surfaced to `DisposeAsync()` callers that join it |

**Why.** Every `IAsyncPagedEnumerable<T>` is `IAsyncDisposable` but not necessarily `IDisposable`, so a sequence
derived from one and released with `Dispose()` leaked it (an HTTP response, a `PipeReader`).

**Migration.** None for code that already disposes asynchronously. A source implementing both interfaces now
sees `DisposeAsync()` instead of `Dispose()` from a synchronous `Dispose()`, so both must release it. When that
`DisposeAsync()` completes asynchronously, `Dispose()` returns before the source is released and cannot throw its
failure; await `DisposeAsync()` on the derived sequence when the release must be complete or its failure observed.
A source whose `DisposeAsync()` throws synchronously (a compiler-generated async iterator disposed while a
`MoveNextAsync` is in flight throws `NotSupportedException`) now makes `Dispose()` throw, as `DisposeAsync()` already
did, when the rest of the release also completes synchronously; do not dispose a sequence while it is being
enumerated.

### Paged ordering evaluates keys like `System.Linq.AsyncEnumerable` (`Order`, `OrderBy`, `ThenBy` and their descending forms)

| Before | After |
|---|---|
| `OrderBy`/`OrderByDescending` called the key selector on every comparison (22 calls for 6 elements) | once per element, in element order, before sorting |
| `ThenBy`/`ThenByDescending` evaluated the subordinate key only to break ties of the keys before it | for every element, like `AsyncEnumerable.ThenBy` |
| `OrderDescending` and descending keys called the comparer with swapped operands (`Compare(y, x)`) | `Compare(x, y)`, the result negated, in the BCL's call order |
| a private index sort over `Comparison<T>` delegates | the ordered paged sequence wraps the BCL `IOrderedAsyncEnumerable<T>` (and implements it) |

Output order is unchanged: both sorts are stable and use the same comparers.

**Why.** The paged ordering operators are aligned with `System.Linq.AsyncEnumerable` (spec B6–B11). Delegating to
the BCL removes a second sort engine and makes the ordered paged sequence an `IOrderedAsyncEnumerable<T>`, which
the asynchronous-key `ThenBy` overloads need.

**Migration.** A subordinate key selector can now be called on any element, including elements whose preceding
keys never tie: make it total (valid for every element). Code that counts key-selector or comparer calls, or depends on the operand order a comparer
receives, must expect the BCL pattern (each key computed once per element; comparisons on the cached keys).

### `OrderBy` / `OrderByDescending` with an asynchronous key stay paged

| Before | After |
|---|---|
| `paged.OrderBy((x, ct) => …)` bound `AsyncEnumerable.OrderBy` and returned `IOrderedAsyncEnumerable<T>`: the pagination was lost | it binds the new paged overload and returns `IOrderedAsyncPagedEnumerable<T>`, with the source's pagination |
| `paged.OrderByDescending((x, ct) => …)`: same | same |

Binary compatible: code compiled against 10.0.x keeps calling the BCL method until it is recompiled.

**Why.** The four asynchronous-key ordering overloads of `System.Linq.AsyncEnumerable` had no paged counterpart
(spec 3.4); without them a paged chain silently degraded to a plain `IAsyncEnumerable<T>`.

**Migration.** Source that assigns the result to an explicit `IOrderedAsyncEnumerable<T>` no longer compiles (the
paged ordered interface does not derive from it): use `var` or `IOrderedAsyncPagedEnumerable<T>`, or call
`AsyncEnumerable.OrderBy(paged, …)` explicitly to keep the BCL type.

### Paged `Take`, `Skip`, `TakeLast`, `SkipLast` accept negative counts; `Take(Range)` streams

| Before | After |
|---|---|
| `paged.Take(-1)` and `paged.TakeLast(-1)` threw `ArgumentOutOfRangeException` (`count`) at the call | an empty sequence; the source is never enumerated |
| `paged.Skip(-1)` and `paged.SkipLast(-1)` threw `ArgumentOutOfRangeException` | `paged` itself is returned (same instance, strategy and disposal), as for `Skip(0)` |
| `paged.Take(1..3)` pulled one element past index 3 before stopping | stops after the third element |
| `paged.Take(..^1)` (any range with an index from the end) buffered the whole source before the first element | streams, holding at most `n` elements for `^n` |
| `paged.Take(^0..^0)`, `paged.Take(^1..^3)` enumerated the whole source to yield nothing | empty without enumerating the source |

**Why.** These operators are now produced from `System.Linq.AsyncEnumerable` (generated overloads, see the
System.AsyncPaged README). The BCL treats a negative count as zero, and the same call must behave the same on a
paged and on a plain `IAsyncEnumerable<T>`. The range changes remove extra pulls (one more database row) and
unbounded buffering.

**Migration.** Code that relied on the exception must validate the count itself
(`ArgumentOutOfRangeException.ThrowIfNegative(count)`) before calling the operator.

### Paged operator results dispose their source (disposal forwarding and fan-out)

| Before | After |
|---|---|
| disposing the result of a paged operator (`paged.Take(…)`, `paged.Where(…)`, …) disposed only its own iterator; the paged source stayed undisposed | disposing the result disposes its paged source, exactly once however often it is disposed; a chain disposes down to the root |
| sequences passed as `second`, `inner` or `third` were not disposed | unchanged: they are never disposed, as in the BCL |
| `var a = p.Where(…); var b = p.Select(…); await a.DisposeAsync();` left `p`, and so `b`, usable | disposing `a` disposes `p`, so `b` is broken (fan-out) |

`Skip(0)`, `SkipLast(0)` and negative `Skip`/`SkipLast` counts return the source itself, so disposing their result
disposes the source directly.

**Why.** The contract of `IAsyncPagedEnumerable<T>` says wrappers must forward disposal; operator results broke it
and leaked the root (an HTTP response, a `PipeReader`, a database reader). Every derived paged sequence is now built
with one internal helper that owns its source (spec 3.5).

**Migration.** When several results share one paged source, do not dispose each branch: dispose the source once,
after every branch is done, or give each branch its own source.

### Paged operator results no longer dispose the operator's iterator

| Before | After |
|---|---|
| disposing a paged operator's result disposed the `AsyncEnumerable` operator's sequence, then the paged source | it disposes the paged source only |

**Why.** The operator's sequence is the BCL iterator its enumerator runs; disposing it from the wrapper, possibly
while another enumeration is running, is not the wrapper's to do. Ordered results already disposed only their
source.

**Migration.** None: the source is still disposed exactly once.

### A sequence without a pagination factory reports its total only

This applies to `AsyncPagedEnumerable.Create(source)` and `source.ToAsyncPagedEnumerable()` without a pagination
factory.

| Before | After |
|---|---|
| `PageSize` = the item count and `CurrentPage` = 1 (0 when empty) | `PageSize` = 0 and `CurrentPage` = 0; `TotalCount` is still the item count (`Pagination.FromTotalCount`) |
| `Take` = the item count, `TotalPages` = 1, `IsLastPage` and `IsPaginated` true (for a non-empty sequence) | `Take` = 0, `TotalPages` null, `IsLastPage` and `IsPaginated` false |
| with `PaginationStrategy.ItemAware`, the enumerator's `PageSize` stayed the item count | it becomes 1, as for any pagination without a page size |

**Why.** The sequence was counted, not read in pages: a page as large as the sequence was invented.

**Migration.** Read `TotalCount`. To report pages, pass a pagination factory. See [MIGRATION.md](./MIGRATION.md).

### Lost races under a snapshot (Xpandables.Events)

| Before | After |
|---|---|
| under SQL Server SNAPSHOT, an append refused because another writer appended first rethrew the provider's `SqlException`, or an `AggregateException` when SQL Server had rolled the transaction back (the re-read sees the snapshot, and SqlClient sets no `SqlState`) | `EventStreamConcurrencyException`, as under READ COMMITTED and PostgreSQL: the unique index's duplicate key (2601) or the snapshot conflict (3960) says the version moved |
| `EventStreamConcurrencyException.ActualVersion` was a `long` | `long?`: `null` when the version cannot be read (the snapshot hides the winner, or the transaction was rolled back) |
| a PostgreSQL 23505 at READ COMMITTED (an event id already stored, say) was reported as a concurrency conflict | the error code counts only under a snapshot (REPEATABLE READ, SERIALIZABLE, SNAPSHOT); otherwise the re-read decides, and a duplicate event id is rethrown as it is |
| the inbox's receive under a snapshot rethrew the duplicate key of a concurrent receive | it reports `PROCESSING` (the winner's retry time unknown) |

**Why.** A lost race must be the same exception, or the same inbox status, whatever the isolation level, and a
duplicate event id is not a race. SqlClient's error number is read from `Exception.Data["HelpLink.EvtID"]`, where
`SqlException` writes it, without referencing SqlClient.

**Migration.** Catch `EventStreamConcurrencyException` rather than the provider's exception, and read `ActualVersion` as
nullable. See [MIGRATION.md](./MIGRATION.md).

### `AddXEventConsumer` registers a consumer once; a factory wins (Xpandables.Events)

| Before | After |
|---|---|
| `AddXEventConsumer<TEvent, TConsumer>(factory)` added a descriptor on every call: the consumer ran once per registration | a registration with a factory replaces the same consumer's earlier registrations (the generated one included), so it runs once and through the factory; one without a factory adds nothing when the consumer is registered |
| a factory typed as an interface or an abstract class | still added on every call: it names no consumer |

**Why.** A consumer that runs twice handles each event twice; the factory is what the caller asked for.

**Migration.** None, unless a consumer was meant to run twice: register two distinct consumer types.

### Pipeline behaviors are registered once (Xpandables.Handlers)

| Before | After |
|---|---|
| `AddXPipelineBehavior<…>()` (and the pre-, post-, stream and paged forms) added a descriptor on every call: a second call of the generated `AddX{Assembly}Handlers` ran each behavior twice per request | `TryAddEnumerable`: the same behavior type for the same service is registered once; different behaviors of one request are all kept |

**Why.** Handlers, resolvers and the built-in behaviors were already idempotent; user behaviors were the exception,
and a behavior that logs, audits or charges must not run twice because registration ran twice.

**Migration.** A behavior meant to run twice per request is now registered once: register two distinct behavior types.
See [MIGRATION.md](./MIGRATION.md).

### Asynchronous methods of Xpandables.Net validate their arguments at the call

| Before | After |
|---|---|
| a null argument to `Optional<T>.MapAsync`/`BindAsync`/`EmptyAsync`, the `Task<Optional<T>>` extensions (`SelectAsync`, `SelectManyAsync`, `MapAsync`, `BindAsync`, `EmptyAsync`), `FirstOrEmptyAsync` or `TryAsync` faulted the returned task | it throws `ArgumentNullException` at the call, before any task is returned |

**Why.** Argument errors are the caller's bug and belong to the call, as everywhere else in the library
(`ThrowExceptionExtensions` already did so); a faulted task surfaced them only when awaited, or never.

**Migration.** Catch `ArgumentNullException` around the call rather than around the `await`, if you relied on the
faulted task.

### `UseXServicesGeneratedAsync` validates its argument before returning its task

| Before | After |
|---|---|
| `UseXServicesGeneratedAsync(null)` returned a faulted task | it throws `ArgumentNullException` at the call |
| a cancelled token was seen only by the services that observe it | it is checked before each service: `OperationCanceledException` |

**Why.** Argument validation belongs to the call, not to the task; cancellation is observed between services.

**Migration.** Catch `ArgumentNullException` at the call, if you relied on the faulted task.

### Generators report `XGN001` for a registration class a referenced assembly already declares

| Before | After |
|---|---|
| `My.App` and `MyApp` both generated `MyAppHandlerRegistrations` (and the event consumer and validator registrations) silently; a project seeing both got CS0121 on `AddXMyAppHandlers` | the second one built gets warning `XGN001` naming the other assembly |

**Why.** The class names come from the assembly name with its dots and symbols removed; two names can map to one
identifier, and the error only surfaced where both were referenced.

**Migration.** Rename one of the assemblies. In a build that treats warnings as errors, the warning fails it. A
reference bound only through an extern alias is not reported (nothing is ambiguous). A project that references two
such assemblies but generates none of these classes itself gets no `XGN001`, only CS0121 at the call.

### `[Experimental]` and `[Obsolete]` types are registered by the generated code with their ids suppressed

| Before | After |
|---|---|
| a handler, behavior, event consumer, event, validator or validated type marked `[Obsolete]` (warning form) or `[Experimental]` made the generated registration warn (CS0612/CS0618/its `DiagnosticId`) or fail (the `[Experimental]` id) | it is registered and the generated file disables the ids it raises; the error form of `[Obsolete]` (CS0619) is reported (`XHG001`, `XEC001`, `XVA001`) and the type is not registered |
| an `[Experimental]` `IAddService`, `IUseService` or `IMinimalEndpointRoute` broke the generated code | it is registered the same way; `[Obsolete]` ones are still reported (`XSR001`/`XSR002`) and not registered |

**Why.** The generated code only references what the application declared; the warning belongs to the declaration,
where the application already chose to keep the type in use.

**Migration.** None. Expect the registration of a deprecated or experimental type that used to break the build.

### A factory sequence's synchronous `Dispose` releases its inner sequence through `DisposeAsync`

| Before | After |
|---|---|
| `((IDisposable)AsyncPagedEnumerable.Create(factory)).Dispose()` disposed the inner sequence only when it was `IDisposable` (a dual-interface one through `Dispose()`); an `IAsyncDisposable`-only one (`paged.OrderBy(…)`, a user implementation) was never released, and a later `DisposeAsync` did nothing | it starts the inner sequence's `DisposeAsync`; a release that does not complete synchronously ends in the background |

**Why.** Every paged sequence is `IAsyncDisposable`, not necessarily `IDisposable`; the HTTP response or reader
behind it leaked. This is the rule `AsyncPagedEnumerable<T>.Dispose()` already follows.

**Migration.** None.

### Paged `Select` with an asynchronous selector: parameter `selectorAsync` renamed `selector`

| Overload | Before | After |
|---|---|---|
| `Select<TSource, TResult>(this IAsyncPagedEnumerable<TSource>, Func<TSource, CancellationToken, ValueTask<TResult>>)` | `selectorAsync` | `selector` |

`ArgumentNullException.ParamName` for a null selector changes accordingly. `Where`, `TakeWhile`, `SkipWhile` and
the other `Select` overloads keep their names; they are now generated from `System.Linq.AsyncEnumerable`.

**Why.** The paged overloads carry the BCL parameter names, so a named argument binds the paged overload instead of
silently degrading the call to `AsyncEnumerable.Select` (which returns a plain `IAsyncEnumerable<T>`).

**Migration.** Binary compatible. Source using `selectorAsync:` as a named argument: write `selector:`.

### Paged `SelectMany`: BCL parameter names; a `null` inner collection throws `NullReferenceException`

| Overload (selector shape) | Before | After |
|---|---|---|
| `Func<TSource, IEnumerable<…>>`, `Func<TSource, int, IEnumerable<…>>`, `Func<TSource, CancellationToken, ValueTask<IEnumerable<…>>>`, `Func<TSource, int, CancellationToken, ValueTask<IEnumerable<…>>>`, `Func<TSource, int, IAsyncEnumerable<…>>` | `collectionSelector`, type parameter `TCollection` | `selector`, `TResult` |
| `Func<TSource, IAsyncEnumerable<…>>` | `asyncCollectionSelector`, `TCollection` | `selector`, `TResult` |
| `(Func<TSource, IAsyncEnumerable<TCollection>>, Func<TSource, TCollection, TResult>)` | `asyncCollectionSelector` | `collectionSelector` |
| any overload, selector returning `null` | `InvalidOperationException("Collection selector returned null.")` while enumerating | `NullReferenceException` while enumerating |

`ArgumentNullException.ParamName` follows the new names.

**Why.** All 13 overloads are generated from `System.Linq.AsyncEnumerable`: same names, so named arguments bind the
paged overload, and the same exception as the BCL (confirmed with the library owner).

**Migration.** Binary compatible. Rename `collectionSelector:` / `asyncCollectionSelector:` named arguments as in
the table; code catching `InvalidOperationException` from a null inner collection must catch
`NullReferenceException` (better: never return `null`, return an empty collection).

### Paged `Concat`, `Union`, `Intersect`, `Except`, `Zip`: BCL parameter names; `Except` pulls `first` first

| Overload | Before | After |
|---|---|---|
| `Concat`, `Union`, `Intersect`, `Except` (with comparer) | receiver `source`, `other` | receiver `first`, `second` |
| `Union`, `Intersect`, `Except`, `Distinct`, `DistinctBy` (with comparer) | `comparer` required | `comparer = null` |
| `Zip` ×4 | receiver `source`, `other`, type parameters `TSource`, `TOther` | `first`, `second`, `TFirst`, `TSecond` |
| `DefaultIfEmpty(TSource? defaultValue)` → `IAsyncPagedEnumerable<TSource?>` | nullable annotations | `DefaultIfEmpty(TSource defaultValue)` → `IAsyncPagedEnumerable<TSource>` (same CLR signature) |
| `ArgumentNullException.ParamName` | `source`, `other` | `first`, `second` |
| `paged.Except(second)` enumeration order | `second` enumerated completely before the first element of `paged` was pulled | the first element of `paged` is pulled first; an empty `paged` never enumerates `second` |

Output is unchanged. The one-argument `Union/Intersect/Except(source, other)`, `Distinct(source)` and
`DistinctBy(source, keySelector)` overloads keep their signatures and now forward to the aligned ones.

**Why.** These overloads are generated from `System.Linq.AsyncEnumerable`: a named argument (`second:`) now binds
the paged overload instead of degrading the call to the BCL, and `Except` has the BCL's side-effect order (fewer
queries when `first` is empty).

**Migration.** Binary compatible. Replace `other:` with `second:`; static-call syntax naming the receiver
(`SetExtensions.Concat(source: …)`) becomes `first:`. Code relying on `second` being enumerated before `first` must
enumerate it explicitly.

### Paged `ExceptBy`, `IntersectBy`, `UnionBy`: BCL parameter names, validation order and enumeration order

| | Before | After |
|---|---|---|
| receiver / other sequence | `source`, `other` | `first`, `second` |
| both `first` and `keySelector` null (sync overloads) | `ArgumentNullException.ParamName == "keySelector"` | `"first"` (the receiver is validated first) |
| `ExceptBy` enumeration order | `second` enumerated completely before the first element of `first` | the first element of `first` is pulled first; an empty `first` never enumerates `second` |

Output is unchanged.

**Why.** Generated from `System.Linq.AsyncEnumerable`; named arguments (`second:`) now bind the paged overload.

**Migration.** Binary compatible. Replace `other:` with `second:` and a named receiver `source:` with `first:`.

### Paged `GroupBy`: `null` keys form a group; groupings are the BCL's read-only groupings

| | Before | After |
|---|---|---|
| key selector returning `null` (sync) | `InvalidOperationException("Key selector returned null …")` | the `null` key forms its own group |
| key selector returning `null` (async overloads) | `ArgumentNullException` (`key`) | the `null` key forms its own group |
| grouping objects | a private `record` (value equality over key and list reference), not an `IList<T>` | the BCL grouping: reference equality, implements a read-only `IList<T>` (mutation throws `NotSupportedException`) |
| `resultSelector` input | a mutable `List<TSource>` | the read-only grouping |
| both `source` and `keySelector` null (`GroupBy(keySelector, elementSelector, resultSelector)`) | `ParamName == "keySelector"` | `"source"` |
| `where TKey : notnull` on the 8 comparer/async overloads | present | removed (the three one-selector overloads dropped it too) |

**Why.** The eight overloads are generated from `System.Linq.AsyncEnumerable`; the three shorter overloads forward to
them, so every paged `GroupBy` behaves like the BCL.

**Migration.** Code catching the exceptions to detect a `null` key must test for the `null` group instead. Code
that mutated the list handed to `resultSelector`, or compared groupings by value, must copy the elements
(`items.ToList()`) first.

### Paged `Join`, `GroupJoin`: BCL names; `outer` is pulled first; `null` keys never match

| | Before | After |
|---|---|---|
| receiver / type parameter | `source`, `TSource` | `outer`, `TOuter` |
| `comparer` (sync overloads) | required | `= null` |
| `where TKey : notnull` (4 overloads) | present | removed |
| enumeration order | `inner` enumerated completely before the first `outer` element | the first `outer` element is pulled first; an empty `outer` never enumerates `inner` |
| `null` keys | `InvalidOperationException` (sync) / `ArgumentNullException` (async) | never match: `Join` skips the element, `GroupJoin` passes an empty group |
| `GroupJoin` `resultSelector` input | a mutable `List<TInner>` | the BCL grouping (read-only; `Add` throws `NotSupportedException`) |
| `ArgumentNullException.ParamName` for the receiver | `source` | `outer` |

The five-argument `Join`/`GroupJoin` overloads keep their signatures and forward to these.

**Why.** Generated from `System.Linq.AsyncEnumerable`: same results, same side-effect order and same null-key
semantics as the BCL (fewer queries when `outer` is empty).

**Migration.** Binary compatible. A named receiver `source:` becomes `outer:`. Code relying on the exception for a
`null` key must filter or test for it explicitly; code mutating the `GroupJoin` inner list must copy it.

### Paged `LeftJoin`, `RightJoin`: BCL names, enumeration order and `null` keys

| | Before | After |
|---|---|---|
| receiver / type parameter | `source`, `TSource` | `outer`, `TOuter` |
| `where TKey : notnull` | present | removed |
| `LeftJoin` enumeration order | `inner` enumerated completely before the first `outer` element | the first `outer` element is pulled first; an empty `outer` never enumerates `inner` |
| `RightJoin` enumeration order | `outer` (the paged receiver) enumerated completely before the first `inner` element | the first `inner` element is pulled first; an empty `inner` never enumerates `outer` |
| `null` keys | throw | never match: `LeftJoin` yields `(outer, default)`, `RightJoin` yields `(default, inner)` |
| `ArgumentNullException.ParamName` for the receiver | `source` | `outer` |

**Why.** Generated from `System.Linq.AsyncEnumerable`, so a paged outer join returns the same rows, in the same
side-effect order, as the BCL.

**Migration.** Binary compatible. A named receiver `source:` becomes `outer:`. Code relying on the exception for a
`null` key must handle the unmatched row instead.

### Paged `CountBy`, `AggregateBy`: parameter `comparer` renamed `keyComparer`; `null` key exception type

| | Before | After |
|---|---|---|
| `CountBy` ×2, `AggregateBy` ×4 comparer parameter | `comparer` | `keyComparer` |
| sync `AggregateBy` with a key selector returning `null` | `InvalidOperationException` | `ArgumentNullException` (`ParamName == "key"`), as the async overloads already did |
| both `source` and `keySelector` null (sync `CountBy`, `AggregateBy`) | `ParamName == "keySelector"` | `"source"` |

`Index` and `Shuffle` are unchanged (now generated).

**Why.** Generated from `System.Linq.AsyncEnumerable`: `keyComparer:` binds the paged overload instead of degrading
the call to the BCL, and the exceptions match the BCL.

**Migration.** Binary compatible. Replace the named argument `comparer:` with `keyComparer:` on `CountBy` and
`AggregateBy`; catch `ArgumentNullException` instead of `InvalidOperationException` for a `null` key.

### `AsyncPagedFactoryEnumerable<T>` views share one factory call and apply their strategy (Xpandables.AsyncPaged)

Before, every view `WithStrategy` returned from `AsyncPagedEnumerable.Create(factory)` or
`HttpContent.ReadFromJsonAsAsyncPagedEnumerable` invoked the factory again (re-reading an HTTP body already consumed)
and enumerated with the sequence's strategy instead of its own. Now the factory runs once, on first use by any view,
and every view shares its result; a view enumerates it with its own strategy (the enumerable `Create(factory)` returns
keeps the sequence's own strategy); disposing any view disposes the shared sequence. A factory returning `null` throws
`InvalidOperationException`.

**Why.** A second view over an HTTP response failed on the consumed body, and `WithStrategy` had no effect. The views
share that one read: the pagination can come from one view and the items from another, but the items are enumerated
once across them.

**Migration.** A caller that relied on each view running the factory again creates a new enumerable per read.

### `MaterializeAsync()` reports `PageSize` and `CurrentPage` 0 (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `await p.MaterializeAsync()` over 7 items → `PageSize 7`, `CurrentPage 1`, `TotalCount 7` | `PageSize 0`, `CurrentPage 0`, `TotalCount 7` (`Pagination.FromTotalCount(7)`) |
| over an empty source → `PageSize 0`, `CurrentPage 1`, `TotalCount 0` | `PageSize 0`, `CurrentPage 0`, `TotalCount 0` |

`MaterializeAsync(pageSize, currentPage)` is unchanged.

**Why.** The materialized items are the whole result, not a page. The two materializers disagreed —
`ToMaterializedAsyncPagedEnumerableAsync(IAsyncEnumerable)` already used `Pagination.FromTotalCount` — and an empty
source described "page 1 of size 0".

**Migration.** Read the item count from `TotalCount`, not `PageSize`. To describe a page, call
`MaterializeAsync(pageSize, currentPage)`.

### `WithManualPagination`, `WithPageAwarePagination`, `WithItemAwarePagination` name their receiver `source` (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `WithManualPagination<TSource>(this IAsyncPagedEnumerable<TSource> enumerable)` (same for the other two) | `(this IAsyncPagedEnumerable<TSource> source)` |
| `ArgumentNullException.ParamName == "enumerable"` for a null receiver | `"source"` |

The aliases `WithNoStrategy`, `WithPerPageStrategy` and `WithPerItemStrategy` keep `enumerable` and are hidden from
IntelliSense (still callable).

**Why.** Every other paged operator, and `System.Linq.AsyncEnumerable`, names the receiver `source`.

**Migration.** Binary compatible. Only static-call syntax naming the receiver
(`IAsyncPagedEnumerableStrategyExtensions.WithManualPagination(enumerable: p)`) changes to `source: p`. Prefer the
three `With*Pagination` methods to the hidden aliases.

### `WindowedMin` and `WindowedMax` accept `null` values (Xpandables.AsyncPaged)

| Before | After |
|---|---|
| `Paged("b", null, "a").WindowedMin(2, s => s)` threw `NullReferenceException` | yields `[null, null]` |
| `WindowedMax(2, s => s)` on the same source threw | yields `["b", "a"]` |

The existing `where TValue : IComparable<TValue>` overloads now forward to new
`(…, IComparer<TValue>? comparer = null)` overloads without the constraint. Among values the comparer finds equal,
the most recent is returned, as before.

**Why.** The constrained overloads called `CompareTo` on the stored value, so a `null` value crashed. Comparisons
now go through `IComparer<TValue>` (`Comparer<TValue>.Default` unless one is given), as `Enumerable.Min`/`Max` do;
`Comparer<T>.Default` orders `null` before every other value.

**Migration.** Code that relied on the exception must filter the `null` values first, or pass a comparer that
orders them as needed.

### Paged LINQ operators: parameter renames (named arguments)

Every paged overload now carries the parameter names of its `System.Linq.AsyncEnumerable` counterpart. Positional
calls are unaffected; a named argument or a static call naming a parameter must use the new name. The entries
above give the per-family details; this table collects every rename.

| Operator | Old name | New name |
|---|---|---|
| `Select` (asynchronous selector) | `selectorAsync` | `selector` |
| `SelectMany` (one selector, sync/indexed/asynchronous/`IAsyncEnumerable`) | `collectionSelector`, `asyncCollectionSelector`, type parameter `TCollection` | `selector`, type parameter `TResult` |
| `SelectMany` (`IAsyncEnumerable` collection selector with a result selector) | `asyncCollectionSelector` | `collectionSelector` |
| `Concat`, `Union`, `Intersect`, `Except` | receiver `source`, `other` | receiver `first`, `second` |
| `Zip` ×4 | receiver `source`, `other`, type parameters `TSource`, `TOther` | `first`, `second`, `TFirst`, `TSecond` |
| `ExceptBy`, `IntersectBy`, `UnionBy` | receiver `source`, `other` | receiver `first`, `second` |
| `Join`, `GroupJoin` (comparer and asynchronous overloads) | receiver `source`, type parameter `TSource` | receiver `outer`, type parameter `TOuter` |
| `LeftJoin`, `RightJoin` | receiver `source`, type parameter `TSource` | receiver `outer`, type parameter `TOuter` |
| `CountBy` ×2, `AggregateBy` ×4 | `comparer` | `keyComparer` |
| `Order`, `OrderDescending` (comparer overloads) | type parameter `TSource` | type parameter `T` |
| `WithManualPagination`, `WithPageAwarePagination`, `WithItemAwarePagination` | receiver `enumerable` | receiver `source` |

The hidden EXTRA overloads (`Union`/`Intersect`/`Except(source, other)`, the comparer-less `Join`/`GroupJoin`, and
the `WithNoStrategy`/`WithPerPageStrategy`/`WithPerItemStrategy` aliases) keep their old names.

**Why.** A named argument with the BCL name used to bind the BCL overload and silently drop the pagination; with the
same names, it binds the paged overload.

**Migration.** Binary compatible. Rename the named arguments as in the table.

### AggregateStore and Aggregate: nothing lost on a failed append; versions before handlers (Xpandables.Events)

- A failed append (conflict, database error, consumer that throws, cancellation) leaves the aggregate's events
  uncommitted and puts the drained pending integration events back: a retry resends everything. Before, the events were
  dequeued before the transaction, so a retry reported success and saved nothing.
- Both `AppendAsync` overloads share one path: integration events added by domain consumers while the domain events are
  published land in the same transaction's outbox; integration events are enqueued even without domain events; the
  scheduler is signalled only when outbox rows were written.
- A snapshot is taken when an append crosses a multiple of `SnapshotFrequency` events (before: only when the last
  version was a multiple); `SnapshotFrequency <= 0` disables snapshots (before: `DivideByZeroException` in every append).
- An event appended from an event handler gets the next version, after the event being handled; while the aggregate
  replays its history such appends are skipped (the raised event is already in the history); a handler that throws takes
  back its event. Integration events queued before an append go back to the buffer when it fails; those the domain
  consumers added are dropped (a retry publishes again and they add them again).
- `IAggregate.ExpectedStreamVersion` is the persisted version (before: the in-memory version, uncommitted events
  included). Reading from a snapshot sets the aggregate's `StreamId` and `StreamVersion` from the snapshot (an
  `Aggregate`'s `Restore` only rebuilds state).

**Migration.** None for callers of `Aggregate`. A custom `IAggregate` implementation (not derived from `Aggregate`) must
return the persisted version from `ExpectedStreamVersion` (the store no longer computes `StreamVersion - pending`), and,
as an `IOriginator`, set its identity and `StreamVersion` in `Restore`. Without an ambient request scope the store now
runs the domain consumers in its own scope (they used to be resolved from the root provider).

### Snapshots persist the memento by its own type (Xpandables.Events)

The snapshot row stores the memento serialized by its runtime type, under its `[CacheType]` name (else its type name),
and a new `StreamVersion` column; `ISnapshotEvent`/`SnapshotEvent` gain `StreamVersion` (`-1`, unknown, by default: such a
snapshot is ignored and the stream replayed in full). A soft delete also hides the stream's snapshots. Before, the memento (declared
`IMemento`) was written as `{}` and every read of a snapshotted aggregate failed.

**Migration.** Mark memento types `[CacheType]` and add them to the JSON serializer context; add the `StreamVersion`
column (MIGRATION); delete existing snapshot rows (their memento was never written).

### EventStore: inclusive reads, versions and deletes (Xpandables.Events)

- `ReadStreamRequest.FromVersion` and `ReadAllStreamsRequest.FromPosition` are inclusive, as documented (before:
  exclusive); `ReadAllStreamsRequest.MaxCount = 0` means no limit (before: no rows).
- `AppendRequest.ExpectedVersion = null` appends after the stream's current version (before: numbering from 1);
  `AppendResult` reports the first and last assigned versions in that order (before: swapped).
- A soft delete also sets `DeletedOn` and hides the stream from reads, `GetStreamVersionAsync`, `StreamExistsAsync`,
  subscriptions and the snapshot lookup; appends continue its numbering. A hard delete also deletes the stream's
  snapshots.
- `AppendToStreamAsync` throws `ArgumentException` for an event that is not an `IDomainEvent` (before: dropped).

**Migration.** A caller reading "after" a version passes that version + 1.

### Publishing (Xpandables.Events)

- `CompositeEventPublisher` does not pass domain events to its `EventBusPublisher` members (before, every aggregate save
  failed once `AddXEventBus` and `AddXCompositeEventPublisher` were combined).
- `AddXEventSubscriber()` shares the publisher's `EventPublisherSubscriber` singleton; `AddXEventSubscriber(ServiceLifetime)`
  is removed (E2c).
- `PublishAsync(IEnumerable<IEvent>)` publishes one event after another, in order (before: concurrently).
- Without an ambient request scope, DI consumers are resolved in a new scope per dispatch (before: from the root
  provider).
- DI consumers are dispatched polymorphically: consumers of the event's type, then of its base types, then of its
  interfaces, one after another. `EventRegistryMode.Default` registers `StaticEventConsumerRegistry`;
  `EventConsumerRegistry` is removed (E2c). `IEventConsumerRegistry.GetWrappers(Type)` is a new default interface member.
- A subscriber that throws synchronously no longer stops the other subscribers and consumers.

**Migration.** A consumer of a base type or an interface now also receives derived events.

### Inbox keyed per consumer; table scripts match the entities (Xpandables.Events)

The inbox primary key is `(KeyId, Consumer)` (entity and scripts): two inbox consumers of one event both work (before,
the second failed with a key violation). A concurrent first receive is reported as `PROCESSING`. The SQL Server script's
default table names are `EventDomain`/`EventInbox`/`EventOutbox`/`EventSnapshot` (as the entities); the SQLite drop script
drops the tables; column widths follow the entities (correlation/causation 100, `EventName`, `StreamName`, `Consumer`
500); PostgreSQL date columns are `TIMESTAMPTZ`.

**Migration.** Existing tables are not altered by the scripts (`IF NOT EXISTS`): apply the statements in MIGRATION.

### Reflection paths removed; consumers registered by generation (Xpandables.Events)

Removed: `AddXEventTypes(assemblies)`, `AddXEventConsumers(assemblies)`, `AddXEventConsumerInboxBehavior()`,
`AddXEventConverters(assemblies)` (now `AddXEventConverters()`, the four built-in converters),
`Aggregate.On<TEvent>(Delegate)` and `Aggregate.On(Type, Delegate)`. Xpandables.Events now brings Xpandables.Generators:
each assembly declaring consumers gets `AddX{Assembly}EventConsumers()`; `AddXInboxEventConsumer<TEvent, TConsumer>()`
registers one inbox consumer by hand. The built-in entities are `[DataRecord]`s; a custom entity given to the stores must
be one too.

An open consumer (`Audit<TEvent> : IEventConsumer<TEvent>`), which the scan registered as an open service that the
container closed for any event, is now closed over the events declared in its own assembly only: an event of a referenced
assembly is not delivered to it unless registered by hand (`AddXEventConsumer<OrderPlaced, Audit<OrderPlaced>>(null)`).
A consumer that is `file`-local or nested in a generic type is not registered (`XEC001`).

The scan registered sealed classes only; the generated registration takes every non-abstract class. A non-sealed consumer
is now registered, and a non-abstract consumer with a non-abstract subclass registers both: the event reaches each of
them. Make the base abstract (or keep the interface on one class only) to keep one.

**Why.** They scanned assemblies, closed generics at run time or invoked delegates by reflection
(`[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`, `Delegate.DynamicInvoke`); the library has no reflection path.

**Migration.** See MIGRATION, *Migrating to Xpandables.Events 10.1.0*.

### AggregateStore: rollback is not cancellable (Xpandables.Events)

A failed append rolls back with `CancellationToken.None` (before, a cancelled caller token failed the rollback itself,
and the rollback's `OperationCanceledException` replaced the original exception).

**Migration.** None.

### SQLite event tables (Xpandables.Events)

`SqliteEventTableScripts`: `Sequence` columns default to 0 (Xpandables.Data 10.1.0 omits database-generated columns from
INSERT; the triggers number rows inserted with 0), the inbox table gains `EventName` and loses `EventData`, as the SQL
Server and PostgreSQL scripts. An existing SQLite database keeps its tables (`CREATE TABLE IF NOT EXISTS`): add the
default and the column by hand.

### Inbox: deferred events throw instead of being acknowledged (Xpandables.Events)

`InboxEventConsumerBehavior` throws the new `InboxEventDeferredException` (`EventId`, `Consumer`, `Status`, `RetryAfter`)
for an event another receiver is processing, one that failed and waits for its retry, and one suspended; it used to
return, so the broker acknowledged a message that was never processed. `DUPLICATE` still returns.
`IInboxStore.ReceiveAsync` now reports `ONERROR` (was `PROCESSING`) for a failed event waiting for its retry, reclaims an
expired `PROCESSING` lease (before, a crashed receiver left the row `PROCESSING` forever), claims a retry with one
conditional update (two receivers no longer both get `ACCEPTED`), and suspends an event after `InboxOptions.MaxAttempts`
attempts (default 10; receives return `SUSPENDED`, a warning is logged). `InboxReceiveResult` gains `RetryAfter` and
`ClaimId`; `CompletedInboxEvent`/`FailedInboxEvent` gain `ClaimId`, which restricts the update to the row still holding
that claim; the lease without a visibility timeout is `InboxOptions.Lease` (5 minutes). The
attempt counts when the event is received (`FailAsync` no longer increments `AttemptCount`); the retry delay is
`SchedulerOptions.EventRetryBaseDelay` (20 s) doubled per attempt up to `EventRetryMaxDelay` (10 min) — it was a fixed
20…320 s ladder.

**Migration.** A broker consumer catches `InboxEventDeferredException` and does not acknowledge the message (nack and
requeue, or let the broker redeliver it). Code comparing `ReceiveAsync` with `PROCESSING` to detect a backing-off event
compares with `ONERROR`.

### Outbox scheduler: claim, lease, parking and health (Xpandables.Events)

- The outbox claims with one claim id and re-tests the eligibility in the claiming update: a row completed, failed or
  claimed by another worker in between is no longer claimed again (it could be published twice). The attempt counts at
  claim time (`FailAsync` no longer increments `AttemptCount`), so an event that crashes or hangs its worker reaches the
  limit. The retry delay comes from `SchedulerOptions.EventRetryBaseDelay`/`EventRetryMaxDelay` (20 s doubling to 10
  min; was 20…320 s).
- `IOutboxStore`: `DequeueAsync` is replaced by `ClaimAsync` (returns `OutboxClaim`: claim id, events, attempt counts);
  new `ReleaseAsync` and `CountParkedAsync`; `FailAsync` returns the ids of the rows it updated.
  `CompletedOutboxEvent`/`FailedOutboxEvent` gain `ClaimId`, which restricts the update to rows still holding that claim.
  (Final shape from E2c: plain interface members, no defaults.)
- `SchedulerOptions.BatchSize` is at most 1000 (`[Range(1, 1000)]`; the claim passes one parameter per event id).
  New options: `ClaimLease` (derived from the batch when not set: the fixed 5-minute lease let another instance reclaim a
  batch still being published), `EventRetryBaseDelay`, `EventRetryMaxDelay`.
- `Scheduler` publishes with `Parallel.ForEachAsync`, each event in its own DI scope (was one scope per batch), each
  bounded by `EventProcessingTimeout` even when the consumer ignores its token. Raising `MaxConcurrentProcessors` at run
  time no longer throws (it broke the options listeners registered after the scheduler's).
- Health: a run fails when more than half of the *claimed* events failed (was: more than half of `BatchSize`); an empty
  poll no longer resets the count while failed events wait for their retry; a run in which every event failed counts for
  the circuit breaker. An event reaching `MaxSchedulerRetries` is parked: Warning log, `Scheduler.ParkedEvents`, and
  `SchedulerHealthCheck` reports `Degraded` while parked events exist. `HostedScheduler` backs off on
  `IScheduler.ConsecutiveFailures` (its own error count is gone) and a wake-up signal during a backoff runs the next
  cycle at once.
- Shutdown releases claimed events not yet attempted (pending, attempt not counted; before: failed, attempt counted); an
  event published before the cancellation is recorded as completed (before: failed, then published again).
- A registered `TimeProvider` drives leases, retries, timeouts, the breaker and the backoff.

**Migration.** Lower a `BatchSize` above 1000. A custom `IOutboxStore` implements `ClaimAsync`, `ReleaseAsync`,
`CountParkedAsync` and the new `FailAsync` return in place of `DequeueAsync`; `outbox.DequeueAsync(n)` becomes
`(await outbox.ClaimAsync(n, lease)).Events` followed by completion with the claim id. A consumer relying on sharing one DI
scope with the other events of its batch resolves what it shares as a singleton.

### Subscriptions and appends (Xpandables.Events)

- `EventStore` subscriptions run each poll in their own DI scope and unit of work (when the store comes from DI), survive
  a failing poll or callback (logged, retried with a backoff capped at 30 s; the position does not advance past an event
  whose callback failed), and `DisposeAsync` no longer rethrows. Before, a subscription died silently with its creator's
  scope or on its first error.
- `SubscribeToAllStreams` delivers an event only `SubscribeToAllStreamsRequest.CommitLag` (default 5 s) after it was
  stored, so an event whose transaction commits after a later one's is not skipped.
- `AppendToStreamAsync` throws the new `EventStreamConcurrencyException : InvalidOperationException` (`StreamId`,
  `ExpectedVersion`, `ActualVersion`) for a stale expected version and for a lost race (the database refused the insert and
  the stream's version moved); before, a lost race surfaced as the provider's exception. Inside a transaction the insert
  runs under a savepoint, so the transaction stays usable.

**Migration.** Catch `EventStreamConcurrencyException` (or keep catching `InvalidOperationException`). Set
`CommitLag = TimeSpan.Zero` to deliver without the lag.

### One events unit of work; factory registrations and obsolete members removed (Xpandables.Events)

- `EventStore`, `OutboxStore`, `InboxStore` and `AggregateStore` take the keyed events unit of work
  (`[FromKeyedServices(EventStoreServiceKeys.UnitOfWork)] IDataUnitOfWork`), registered by the new
  `AddXEventUnitOfWork(factory?)` (by default the scope's `IDataUnitOfWork`). Before, `AggregateStore` began its
  transaction on the default unit of work while a store built from a factory wrote through another one: the events and
  the outbox rows were not in the aggregate's transaction.
- Removed: `AddXEventStore(Func<IServiceProvider, IDataUnitOfWork>?)`,
  `AddXEventStore<TDataEventDomain, TDataEventSnapshot>(factory)`, `AddXOutboxStore<TDataEventOutbox>(factory)`,
  `AddXInboxStore<TDataEventInbox>(factory)`; `AddXOutboxStore`, `AddXInboxStore` and `AddXAllEventStores` lose their
  factory parameter. Removed obsolete members: `EventConsumerRegistry`, `AddXEventSubscriber(ServiceLifetime)`; and the
  `IEventSourcingExtensions.DequeueUncommittedEvents` extension, which the `IEventSourcing` member always shadowed.
- The event converters derive from the new public `JsonEventConverter<TDataEvent, TEvent>` (JSON payload, type
  resolution, error wrapping; a custom converter overrides `ToData`/`ToEvent`).
- `AddXEventConsumer<TEvent, TConsumer>(factory: null)` and `AddXInboxEventConsumer` register with `TryAddEnumerable`:
  the same consumer registered twice runs once.

**Migration.** `AddXEventStore(factory)` / `AddXAllEventStores(factory)` → `AddXEventUnitOfWork(factory)` plus the plain
registration; a custom entity → `AddXEventStore<EventStore<TDomain, TSnapshot>>()` (outbox, inbox alike);
`EventConsumerRegistry` → `StaticEventConsumerRegistry`; `AddXEventSubscriber(lifetime)` → `AddXEventSubscriber()`.

### Requests completed by generation; caller cancellation (Xpandables.Rests, R1)

- Version 10.1.0; Xpandables.Rests depends on Xpandables.Generators, whose `RestRequestGenerator` completes each request
  in a generated partial declaration: `IRestAttributeBuilder` from its `[Rest…]` attribute, and
  `IRestStreamDeserializer<T>` / `IRestStreamPagedDeserializer<T>` for a streamed response. Such a request, and every
  type containing it, must be declared `partial` (error XRR005; code fix "Make partial").
- `RestAttributeProvider` reads no attribute: a request implements `IRestAttributeBuilder` (generated or by hand) or is
  refused. A request of an assembly compiled without the generator (F#, Visual Basic) implements it by hand.
- The attribute of a request is the most derived one: an attribute declared on a request wins over a `Build` written on
  its base (a `Build` written on the request, or an override of its base's, keeps priority). Several `[Rest…]`
  attributes on one request (reflection threw `AmbiguousMatchException`) are error XRR004; a `file`-local request is
  error XRR002; an attribute generated code cannot rebuild is error XRR001; a stream element type generated code cannot
  name is error XRR003.
- An `IRestStreamDeserializer<T>` registered in the container no longer replaces a request's deserializer: the request
  implements the interface itself.
- Removed: both `AddXRestStreamDeserializers` overloads (assembly scanning, `MakeGenericType`), the
  `IRestStreamDeserializerResolver(<T>)` / `IRestStreamPagedDeserializerResolver(<T>)` contracts and their classes,
  `IRestStreamDeserializerFactory`, `IRestStreamPagedDeserializerFactory`, `IRestStreamDeserializerProvider`,
  `IRestStreamPagedDeserializerProvider` and their four classes. `DefaultRestStream(Paged)Deserializer<T>` stay.
- `RestResponseStreamComposer` and `RestResponseStreamPagedComposer` take only `IJsonSerializerContext`: the deserializer
  is the request. `AddXRestRequestComposers` and `AddXRestResponseComposers` register each composer once however often
  they are called.
- `IRestRequestStreamPaged<T>` implements `IRestRequestStreamPaged.ResultType`: a paged request no longer declares it.
- `RestClient` rethrows `OperationCanceledException` when the caller's token is cancelled (it returned a failed
  response, 504); a timeout stays a 408 response. A transport failure is a 503 when the server could not be reached
  (name resolution, connection, TLS, proxy) and a 502 when the exchange failed after it was reached (both were 500);
  an `HttpRequestException` with a status code keeps it; other failures take the System.Net mapping (`IOException` 500).
- Configuration errors throw the new `RestConfigurationException` (an `InvalidOperationException`) instead of coming
  back as a 405 or 500 result: no JSON metadata for a body, result or stream element type; a `Location` or `BodyFormat`
  that disagrees with the interfaces the request implements (an `IRestPathString` without `Location.Path` used to go
  out with its `{placeholders}`); a path that is not a valid URI; a request without `IRestAttributeBuilder`.
- A request with no parameters and no body is sent (it was refused: "No request builder found"). Request interceptors
  write into the message that is sent (their headers were discarded); the message is disposed when an interceptor or
  a composer fails.
- `Accept-Language` is no longer sent by default (it was `CurrentCulture`): `AddXRestAcceptLanguage()` sends
  `CurrentUICulture`.
- Retries apply to `RestRetryOptions.RetryableMethods`, by default GET, HEAD, OPTIONS, TRACE, PUT and DELETE: a POST or
  a PATCH is sent once.
- A binary response body is a `Stream` readable until the response is disposed; `ToRestResponse<T>()` hands over what
  the response owns (the result value, the HTTP response of a stream) to the converted response, which the caller
  disposes.
- Sends are isolated: a request built with `RestRequestBuilder` is immutable (it owns a copy of the builder's state and
  hands out read-only views), and the values its path, authentication and headers factories compute belong to one
  send. `RestClient` takes the caller's `IServiceProvider` (the scope that resolved it) in its constructor and passes it
  to attribute builders, factories, composers and interceptors, which the default request and response factories
  resolve per call instead of capturing in a singleton. Failure results no longer carry
  `HttpClient.DefaultRequestHeaders` (typically `Authorization`).
- `IRestAttributeProvider.GetRestAttribute(request, serviceProvider)` replaces `GetRestAttribute(request)`;
  `RestAttributeProvider` has no constructor parameter. `RestRequestContext` and `RestResponseContext` have
  `Services`, which `RestClient` sets and the factories require (`ArgumentException` without them).
- `RestRequestFactory` and `RestResponseFactory` take only an optional logger (R2: `RestResponseFactory` none): they resolve composers and interceptors
  from the context's `Services` for each call (composers and interceptors passed to their constructors used to be
  ignored once a client set the services). `AddXRestRequestFactory<T>()` / `AddXRestResponseFactory<T>()` register a
  singleton. The request factory configures the context's `Message` in place (method, URI, Accept) instead of replacing
  it.
- A request with values to send (a part interface) that no registered composer handles throws
  `RestConfigurationException` naming `AddXRestRequestComposers()`; "No composer found" for a response throws it too.
- The built-in composers are registered as singletons (stateless).
- `RestRequest.Empty` and `RestResponse.Empty` are removed: shared disposable instances. Converting a disposed `RestResponse` throws `ObjectDisposedException`.
- `IRestClient.SendAsync<TRestRequest>` no longer requires a class: a struct request can be sent.
- A stream or paged request built with `RestRequestBuilder` is its own deserializer.
- Xpandables.Net: `DefaultJsonSerializerContext.ResolveJsonTypeInfo` throws the documented `InvalidOperationException`
  for a type without metadata (the `NotSupportedException` of `GetTypeInfo` escaped).

**Migration.** See MIGRATION.

### Correctness, performance and API cleanup (Xpandables.Rests, R2)

- `RestSettings.DataFormat`, `RestSettings.ContentType.DataFormats` and `RestAttribute.DataFormat` are removed: the
  setting never changed what was sent (an `Xml` request still sent JSON).
- `RestSettings.ContentType` keeps `Apng`, `JsonHeader` and `XmlHeader`; its twenty constants that repeated
  `System.Net.Mime.MediaTypeNames` (`Json`, `JsonPatch`, `JsonProblem`, `Xml`, `Pdf`, `Zip`, `FormUrlEncoded`,
  `OctetStream`, images, texts, multiparts) are removed.
- `RestLogLevel` is removed: `RestClientOptions.LogLevel` is a `Microsoft.Extensions.Logging.LogLevel`.
- `RestRequestBuilder` verbs take `path` / `pathFactory` (were `url` / `urlFactory`): a break for named arguments only.
- `RestAttribute` is immutable: `Location`, `BodyFormat`, `ContentType`, `Accept`, `IsSecured` and `Scheme` are `init`.
  The generated `IRestAttributeBuilder.Build` returns one shared instance per request type, and an interceptor can no
  longer change `context.Attribute`.
- `IRestHeader.GetHeaders()` returns `IReadOnlyCollection<ElementEntry>` (was `ElementCollection`); an implementation
  may still return an `ElementCollection`. A built request hands out a read-only snapshot.
- `RestResponseContext` is sealed and has no `IsAborted` (it was init-only and always false in the factory);
  `RestResponseFactory` has no constructor parameter (its only log was that dead branch).
- `IRestStreamDeserializer(<T>)` and `IRestStreamPagedDeserializer(<T>)` have no `ResultType`: it repeated
  `IRestRequestStream<T>.ResultType` on the same request.
- `RestPatchComposer` takes `IJsonSerializerContext`: an operation value of any type is written (an `int`, a `bool` or
  an array used to fail the request); `[RestPatch]` sends `application/json-patch+json`.
- `HttpClientRequestQueryStringExtensions` and `RestPathStringComposer.AddPathString` move to `RestUriExtensions`
  (`AddQueryString`, `AddPathString`, both extensions of `string`).
- Statuses: an interceptor abort is 499 with an `OperationCanceledException` (was 408) and stops the interceptor loop;
  a 2xx whose body is not the declared result is 502 with the `JsonException` (was the 2xx, `IsSuccess` true without a
  value); a per-attempt timeout of the resilience pipeline is 504 and an open circuit 503 (both were 500).
- A 204 or a body declared empty (`Content-Length: 0`) has no value on every request kind (a plain request got `""`, a
  stream request threw on enumeration). An empty body of unknown length has no value on a plain or result request and is
  an empty page on a paged request; a stream request still throws `JsonException` on enumeration (the BCL reader).
- An `Accept` list with qualities and a content type with parameters are sent (they failed as a 400); a malformed one
  throws `RestConfigurationException`. Cookie values are percent-encoded.
- The header composer runs after the body composers (`Order` 110, was 30): a content header given through `IRestHeader`
  reaches the body; an `Authorization` or `Cookie` header given that way now wins over the basic-auth and cookie
  composers.
- `AddXRestAttributeProvider()`, `AddXRestRequestFactory()` and `AddXRestResponseFactory()` register only when nothing
  is registered, and every `AddXRestClient*` overload adds all three: a custom one is never shadowed.
- `ToRestResponseValidated<T>()` takes the response over (its HTTP response and timeout source) and keeps the headers.
- Every response is read with `ResponseHeadersRead`: a binary download is not buffered before the caller reads it (nor
  logged). Text, JSON and error bodies are buffered once by the client, within `HttpClient.MaxResponseContentBufferSize`.
- Xpandables.AsyncPaged: a paged JSON body whose root is an array throws `JsonException` unless read with
  `topLevelValues: true`, and one whose root is a string, a number, `true`, `false` or `null` throws it too (both yielded
  nothing); an empty body is an empty page (it threw). The items and the pagination come from one parser, whatever is
  asked first; a parse failure is reported to the items and to the pagination alike (the pagination returned `Empty`).
- Xpandables.Net: `HttpHeaders.ToElementCollection()` copies the values as received (`NonValidated`), without the parse
  that normalised them: a list header keeps each received line whole (`Vary: Accept, Origin` is one value
  `"Accept, Origin"`, it was two values `"Accept"` and `"Origin"`).

**Migration.** See MIGRATION.

### Native AOT by generation; archived fixes (Xpandables.AspNetCore.Net, A1)

- Version 10.0.15 → 10.1.0. Xpandables.AspNetCore.Net depends on Xpandables.Generators and flows it (analyzer in every
  project that references the package). No member is annotated `RequiresUnreferencedCode` / `RequiresDynamicCode` any
  more, and none uses reflection.
- Removed, MEF: `UseXServiceExports()`, `UseXServiceExports(Action<ExportOptions>)`,
  `UseXServiceExportsAsync(CancellationToken)`, `UseXServiceExportsAsync(Action<ExportOptions>, CancellationToken)`,
  `IUseServiceExport`, `UseServiceExport`. Replacement: implement `IUseService` (or derive from `UseService`) and call
  the generated `UseXServicesGenerated()` / `UseXServicesGeneratedAsync()`.
- Removed, assembly scanning: `UseXServices(params IEnumerable<Assembly>)` (replacement: `UseXServicesGenerated()`) and
  `AddXMinimalEndpointRoutes(params Assembly[])` (replacement: the generated `AddXMinimalEndpointRoutesGenerated()`,
  which registers each `IMinimalEndpointRoute` of the application with constructor injection).
- `IMinimalEndpointRoute` keeps `AddRoutes(IEndpointRouteBuilder)` only: `AddServices(IServiceCollection)`,
  `AddServices(IServiceCollection, IConfiguration)` and `UseServices(WebApplication)` are removed from the interface and
  from `MinimalEndpointRoute` (they were never called). A route that needs them implements `IAddService` /
  `IUseService`.
- Removed: `HttpContext.GetJsonSerializerOptionsOrDefault()` and `GetMvcJsonSerializerOptionsOrDefault()` (they fell
  back to the reflection-based `JsonSerializerOptions.Default`). Replacement: `GetJsonSerializerOptions()` (and
  `GetMvcJsonSerializerOptions()` in Xpandables.AspNetCore.Mvc).
- `AddXJsonSerializerOptions` adds `ResultJsonContext`, `ElementCollectionContext` and `ElementEntryContext` to the HTTP
  JSON options before applying `configureOptions`, and registers `IJsonSerializerContext` (a
  `DefaultJsonSerializerContext` over those options) besides `JsonSerializerOptions`. Both are TryAdd.
- `AddXResultHeaderWriter()` and `AddXResultEndpointValidator()` register only what is not registered yet (TryAdd);
  `AddXResultHeaderWriter<T>()` and `AddXResultEndpointValidator<T>()` replace.
- Failures are written by one path (middleware, endpoint filter and validator alike): the `IResultHeaderWriter` (a
  default `ResultHeaderWriter` when none is registered), then `IProblemDetailsService.TryWriteAsync`, then
  `TypedResults.Problem` as `application/problem+json` when no writer accepts the request. A 4xx is written as
  `HttpValidationProblemDetails` built from the result's errors (no `ModelStateDictionary`), which also works under
  Native AOT.
- `ResultEndpointValidator` returns a complete response for a failure (it returned a `Result`, which the result filter
  had to be outside of to see): the outcome no longer depends on the filter order. A failure without member errors stops
  the endpoint, and a `ResultException` keeps its status. An `IRequiresValidation` argument without a validator throws
  `InvalidOperationException` (it was skipped, so the endpoint ran unvalidated).
- Content types: `ResultHeaderWriter` sets one only for a success with a value, and only the one the endpoint declares
  for that status (it set `application/json; charset=utf-8` on every response without one, failures and empty bodies
  included). `HttpContext.GetContentType()` returns the type declared for the current status, or null (it returned the
  first declared type, whatever its status). `GetEncoding()` accepts a missing or invalid content type.
- `ResultMiddleware` puts the exception message in the problem title only in Development
  (`IWebHostEnvironment.IsDevelopment()`).
- `DataUnitOfWorkBehavior` does not commit a failed `Result`: the transaction is disposed, which rolls it back. A
  commit failure surfaces as is (the rollback in the `catch` could replace it).
- MVC support moves to Xpandables.AspNetCore.Mvc (see the next entry); Xpandables.AspNetCore.Net no longer depends on
  ASP.NET Core MVC.
- (Xpandables.Generators) The handler generator no longer emits the internal `[Obsolete]` forwarders
  `ServiceCollectionGeneratedHandlerExtensions.AddXHandlersGenerated()` and `GeneratedMediatorRegistration.AddMediator()`:
  call `AddX{Assembly}Handlers(behaviors)` and `AddXMediator()`.
- Route discovery is wider than the scanning it replaces, which registered only the `sealed` classes of the assemblies
  passed to it: `AddXMinimalEndpointRoutesGenerated()` registers every concrete, non-generic route class of the
  application (sealed or not) and the public routes of the referenced libraries that reference an Xpandables assembly.
  A concrete base route and its subclass are both mapped (the same routes twice): make a base route abstract. A route
  of a library you reference is live HTTP surface. A route the application declares but the container cannot build
  (private, a struct, `[Obsolete]`, no public constructor) is reported by warning `XSR002`.
- (Xpandables.Validations) Validators are resolved from the request scope (the factory was a singleton holding the
  root provider); the System.Validations review then removed the factory layer — see its entry.
- (Xpandables.Validations) The validator found for a type runs every validator registered for it, composed in a
  `CompositeValidator<T>` when there are several (the lookup by type took the first, the generic one the last).
- `AddXValidationBehavior<TRequest, TResponse>()` (and the other validation registrations) register the request's
  `ICompositeValidator<TRequest>` over the validators registered for it; validating a request without any throws
  `InvalidOperationException` (an empty composite let every request through).
- A success whose value is a `string` is labelled `text/plain; charset=utf-8` (unless the endpoint declares a non-JSON
  content type); it was labelled with the declared JSON content type, which no JSON reader accepts.
- (Xpandables.Handlers) `HandlerOptions.Default` orders `StreamValidationBehavior` and `PagedValidationBehavior` with
  `ValidationBehavior` (20).
- `AddXAuthorizationPolicyEvaluator()` adds the ASP.NET Core authorization services (`AddAuthorizationCore()`).

### MVC support moves to a new package (Xpandables.AspNetCore.Mvc (new))

- `ControllerResultMvcOptions`, `ControllerResultFilter`, `ControllerResultValidationFilterAttribute`,
  `AddXControllerResultMvcOptions()`, `Result.ToActionResult()`, `ModelStateDictionary.ToResult()`,
  `Result.ToModelStateDictionary()` and `HttpContext.GetMvcJsonSerializerOptions()` move from
  Xpandables.AspNetCore.Net to the new package Xpandables.AspNetCore.Mvc. Namespaces are unchanged: add the package.
  The package is not Native AOT compatible (ASP.NET Core MVC is not).
- The static classes are new: `ToActionResult`, `ToResult`, `ToModelStateDictionary` and `GetMvcJsonSerializerOptions`
  are on `MvcResultExtensions` (they were on `ResultExtensions` / `HttpContextExtensions`), and
  `AddXControllerResultMvcOptions` is on `ControllerResultServiceCollectionExtensions` (a class named
  `MvcServiceCollectionExtensions` collided with ASP.NET Core MVC's, CS0433). Extension-method calls are unchanged.
- `ControllerResultMvcOptions` no longer sets `EnableEndpointRouting = false`.
- `ControllerResultFilter` writes a failure as an `ObjectResult` holding the problem details, with the result's status
  (`application/problem+json`), and a success without a value as a `StatusCodeResult` (a 204 has no body).

### `[Obsolete]` members removed (Xpandables.Handlers, Xpandables.Net)

No member is `[Obsolete]`: a replaced member is removed.

- `IRequestProvider` loses its untyped lookups `Delegate? TryGetHandler(Type)`, `TryGetHandler<TResponse>(Type)`,
  `TryGetStreamHandler<TResponse>(Type)` and `TryGetStreamPagedHandler<TResponse>(Type)`. The typed lookups
  `TryGetHandler<TResponse>(Type, out …)`, `TryGetStreamHandler<TResponse>(Type, out …)` and
  `TryGetStreamPagedHandler<TResponse>(Type, out …)` have no default implementation any more (it adapted the untyped
  ones): a custom `IRequestProvider` implements them.
- `MultipleValidationException` loses its legacy serialization constructor `(SerializationInfo, StreamingContext)` and
  its `GetObjectData` override (`BinaryFormatter` serialization, removed from .NET; `Exception.GetObjectData` is
  obsolete, SYSLIB0051).

### One lookup, generated validators, compiled-once specifications (Xpandables.Validations)

- Version 10.0.15 → 10.1.0. Xpandables.Validations depends on Xpandables.Generators and flows it; no reflection is left
  (no `Requires*`, no `UnconditionalSuppressMessage`).
- Removed: `IValidatorFactory`, `ValidatorFactory` and `AddXValidatorFactory()`, `AddXValidatorFactory(factory)`,
  `AddXValidatorFactory<T>()`. `IValidatorProvider` does the lookup itself (a frozen type → resolver map, built once).
- `ValidatorProvider` is internal: register it with `AddXValidatorProvider()` and use `IValidatorProvider`.
- Removed: `DefaultValidator<T>` (it validated the DataAnnotations attributes with `Validator.TryValidateObject`, by
  reflection). Replacement: the attribute validators the generator emits for your types, registered by the generated
  `AddX{Assembly}Validators()`.
- Removed: `AddXValidators(params IEnumerable<Assembly>)` (assembly scanning). Replacement: the generated
  `AddX{Assembly}Validators()`, or `AddXValidator<T, TValidator>()` per validator.
- Removed: `AddXCompositeValidator()` (open-generic registration). Replacement: `AddXCompositeValidator<T>()` (closed),
  which `AddXValidator<T, TValidator>()` calls.
- `Validator<T>` loses its protected `ServiceProvider` property and its `(IServiceProvider)` constructor: a validator
  takes its services in its constructor.
- The extensions class `IValiadatorExtensions` is renamed `ValidatorServiceCollectionExtensions` (extension-method
  calls are unchanged).
- Every validator registered for a type runs, composed in a `CompositeValidator<T>` (archive 808dba44): the generated
  attribute validator alongside a custom validator (the default validator used to be dropped when a custom one
  existed), and several custom validators (the lookup by type took the first one).
- `CompositeValidator<T>` throws `InvalidOperationException` when it has no validator (it validated as successful, so
  a request went through unvalidated), and `ArgumentNullException` for a `null` instance.
- `AddXValidatorProvider()` registers only when no provider is registered (it replaced); `AddXValidator<T, TValidator>()`
  also registers the resolver, the composite and the default provider, and registers nothing more when called again.
- The generator runs in every project that references Xpandables.Validations: an attribute it cannot rebuild — one
  whose constructor or type the project cannot access (an `internal` attribute of another assembly inherited from a
  library type, a `typeof` naming a private type, as in `[CustomValidation(typeof(PrivateChecks), "Check")]`) — is
  error XVA003, so code that compiled on 10.0.x can stop compiling. The generated validator also runs first
  (`Order` `int.MinValue`).
- A validator registered as a plain `IValidator<T>` service (without `AddXValidator` or the generated method) is found
  by neither lookup (the generic one used to find it).
- `Specification<T>`: the conversion to `Func<T, bool>` is explicit (implicit, it made `values.Where(specification)`
  and the other `IEnumerable` extension calls ambiguous, CS0121); the predicate is compiled once; equality is the
  expression's; the combining constructors throw `ArgumentNullException` for a `null` operand (was
  `NullReferenceException`).

### Failure rendering, headers, event context and paged streams (Xpandables.AspNetCore.Net A2, Xpandables.AspNetCore.AsyncPaged, Xpandables.Net)

- `Exception.ToResult(statusCode, reason)` (Xpandables.Net) no longer reads `DOTNET_ENVIRONMENT` /
  `ASPNETCORE_ENVIRONMENT`: the title is `reason`, else the status title. `Try`/`TryAsync` failures no longer carry the
  exception message as title in a development process; pass it as `reason` where it may be shown.
- A `ValidationResult` that names no member (Xpandables.Net) is kept under `ValidationResultExtensions.ObjectLevelKey`
  (`$`) instead of being dropped: `ToElementCollection`, `ToResult` and the problem details `errors` carry it.
- `ResultHeaderWriter` writes no `WWW-Authenticate` header on a 401 (it echoed the request `Host` as realm); drops a
  header value that is not visible ASCII (`\t` and `' '`–`'~'`), as it dropped CR/LF; writes `Location` escaped
  (`AbsoluteUri` with the host in IDN form; a relative URI percent-encoded as UTF-8). `WriteAsync` completes
  synchronously.
- `ResultProblemDetailsService`: a supplied problem details object whose only information is `Status = 500` is no
  longer kept — with an exception, it is replaced by the exception's mapping (ASP.NET Core's exception handler
  supplies 500 for every exception it does not map, so every handled exception was answered 500). Another status (one
  the application chose with `StatusCodeSelector` or an `IExceptionHandler`) is kept. The service unwraps
  `TargetInvocationException` and maps `BadHttpRequestException` as the middleware does.
- An exception failure takes its title and detail from the registered `IHttpStatusCodeExtension` (it used System.Net's
  built-in texts).
- `ResultMiddleware`: an `OperationCanceledException` is rethrown only when the request was aborted; any other is
  answered 504 (it wraps a `TimeoutException`) or 500. `ResultMiddleware` and `ResultEndpointFilter` take an optional
  `IProblemDetailsService`.
- `BadHttpRequestException`: the error is keyed by the parameter name (`id`, was `int id`); outside development it is
  the status's generic detail, not the framework's message.
- Endpoint validation: when several validators fail, the first status other than 400 wins (a validator's 403 or 404
  is no longer hidden by an earlier 400), with the title and detail of the failure that set it; errors still
  accumulate.
- `EventContextMiddleware` no longer derives from `Disposable` (it subscribed to option changes on every request; it
  reads `IOptionsMonitor.CurrentValue` per request). A correlation or causation identifier longer than 100 characters
  or outside visible ASCII is ignored. `EventContextOptions` properties are settable (they were init-only, so
  `Configure<EventContextOptions>(…)` could not set them).
- `WithXResultSupport()` rewrites the endpoint's response metadata: `Result<T>` is described as `T` (`text/plain` for a
  string unless a non-JSON type is declared; the description is kept), `Result` as no body. A string value declared
  as a text type without charset is sent with `charset=utf-8`.
- `ResultMiddleware` rethrows an `IOException` raised after the client aborted the request (a reset while reading the
  body) instead of logging it as unhandled and answering it.
- Xpandables.AspNetCore.AsyncPaged 10.0.15 → 10.1.0. `AsyncPagedResult<T>`: a failure after the response started
  aborts the connection (the client used to receive a truncated page that looked complete); a cancellation the
  request did not cause is answered 500 before the response starts.

### One error format, negotiation left to the application (Xpandables.AspNetCore.Mvc)

- `ControllerResultMvcOptions` no longer sets `RespectBrowserAcceptHeader` and `ReturnHttpNotAcceptable`: a request
  whose `Accept` header no formatter serves is answered as MVC's defaults say (not 406).
- `[ApiController]`'s invalid-model response, and the parameterless `ControllerBase.ValidationProblem()`, are the `Result`
  problem details (a `ValidationProblemDetails` with `$` for the model level, a `traceId`, and
  `ProblemDetailsOptions.CustomizeProblemDetails` applied), not MVC's `ProblemDetailsFactory` output:
  `ControllerResultMvcOptions` also configures `ApiBehaviorOptions.InvalidModelStateResponseFactory`, whatever the order
  of `AddControllers()` and `AddXControllerResultMvcOptions()` (which now adds MVC's core services first). MVC's
  `ClientErrorMapping[400]` type and title no longer apply to it.
- `ControllerResultMvcOptions` no longer adds `ControllerResultValidationFilterAttribute` globally: apply
  `[ControllerResultValidationFilter]` where an invalid model should answer with a failure result (it turned a view
  controller's invalid form into a JSON 400).
- `ControllerResultFilter` writes a validation failure as MVC's `ValidationProblemDetails` (it was
  `HttpValidationProblemDetails`, which the XML formatters cannot write), adds `traceId`, and runs
  `CustomizeProblemDetails`.
- `ModelStateDictionary.ToResult()` keys model-level errors `$` (it threw `ArgumentException` on them:
  `ElementCollection` rejects an empty key, so an invalid model with a model-level error was answered 500), merges
  System.Text.Json's root errors (`$`) with them, and gives an error without a message, or with a blank one, the text
  "The input was not valid." (it was dropped).
- `Result.ToModelStateDictionary()` puts `$` errors under the empty key.
- `AddXControllerResultMvcOptions()` is idempotent (`TryAddEnumerable`): calling it twice no longer adds each filter
  twice.

### Soft delete, saving and repositories (Xpandables.EntityFramework)

- Version 10.0.15 → 10.1.0.
- `Remove()` on a soft-deletable entity (the root of its hierarchy implements `IEntity` and maps `DeletedOn`, as
  `Entity<TKey>` does) soft-deletes it: only `DeletedOn` is written (it was a delete), and the entity is detached once
  saved. A named query filter, `SoftDeleteQueryFilter.Name` (`"Xpandables.SoftDelete"`), hides soft-deleted rows, from
  `ExecuteUpdate` / `ExecuteDelete` too; `IgnoreQueryFilters()` shows them, and
  `IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ExecuteDelete()` deletes rows. An anonymous query filter on such a
  type now fails the model build (EF Core 10 cannot combine it with a named one): name it.
- `DataContext` sets `ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges` (a cascade is applied when
  saving, not as soon as `Remove()` is called), so the dependents of a soft-deleted entity keep their foreign keys.
- `DataContext` stamps `CreatedOn` / `UpdatedOn` / `DeletedOn` in its `SaveChanges(bool)` / `SaveChangesAsync(bool, …)`
  overrides (it handled change-tracker events, which missed `Update()` and `Remove()` of untracked entities); the
  `Dispose()` override, which removed those handlers (and left a pooled context without them), is removed. A context
  overriding `ConfigureConventions` must call `base` (the filter's convention is registered there).
- `EntityUnitOfWork.SaveChanges` / `SaveChangesAsync` save the context directly: no transaction of their own (EF Core
  wraps a save in one; the extra one accepted the changes before its commit, so a commit failure retried by the
  execution strategy saved nothing) and no execution strategy of their own (the context's save applies it).
- EF Core's exceptions are no longer wrapped in `InvalidOperationException`: `DbUpdateConcurrencyException` and
  `DbUpdateException` reach the caller.
- `IEntityUnitOfWork<TContext>` requires `TContext : DataContext` (was `class`).
- `GetRepository<T>()` returns the registered instance of a registered class (it built a new one); an unregistered class
  with only a parameterless constructor is built and receives the context (it failed); an unregistered interface throws
  an `InvalidOperationException` naming `AddXEntityRepository`.
- `EntityUnitOfWork.DisposeAsync(bool)` is no longer `async`; `ObjectDisposedException` names the unit of work (it named
  the context).

### No reflection; SQLite bare tables; transaction, telemetry and paging rules (Xpandables.Data, D4)

- SQL Server table-valued parameters need `DataSqlBuilderOptions.ConfigureTableValuedParameter` (or
  `SqlParameter.ConfigureTableValued`): the application sets `TypeName` and `SqlDbType.Structured` on the provider's
  parameter. It used to be done by reflection; a table type without it now throws `NotSupportedException` when the SQL
  is built.
- Oracle SQL never repeats a placeholder: a repeated fragment (null-safe comparisons, `XOR`, trims, flags) gets its own
  parameters, so such statements carry more parameters. `BindByName` is no longer set on the command, so ODP.NET binds
  by position: raw SQL (`QueryRawAsync`, `ExecuteAsync`, `DataQuerySource.Raw`) must list its parameters in placeholder
  order and use each placeholder once, unless the application sets `OracleConfiguration.BindByName = true`.
- Oracle: a `Guid` is bound as `RAW(16)` bytes (`Guid.ToByteArray()`, `DbType.Binary`), which ODP.NET accepts and the
  reader turns back (it was bound as a `Guid` value ODP.NET rejects); a batch insert is `INSERT INTO … SELECT … FROM DUAL
  UNION ALL …` (`INSERT ALL` gave every row the same identity value).
- SQLite writes bare table names (no schema), `DataQuerySource.Table(name, schema)` included;
  `SqliteDialect.SchemaAsAttachedDatabase` restores `"schema"."table"`. A custom definition from
  `DataBuilder.UseSqlDialect` reaches the connection scope too (`DataConnectionScope(connection, definition)`,
  `DataConnectionScopeFactory(connectionFactory, definition)`), so its savepoint name limit applies.
  New virtual members on `SqlDialectDefinition`: `QualifyTable`, `BindsParametersByPosition`, `MaxSavepointNameLength`.
- Transactions: a savepoint inside an ambient `TransactionScope` throws `NotSupportedException`; a savepoint name longer
  than the dialect allows throws `ArgumentException`; `HasActiveTransaction` is true in an active ambient transaction;
  a participant rolled back after its outer transaction completed throws, and its disposal then does nothing; a
  rollback-only commit whose rollback fails keeps its "inner transaction rolled back" message, the failure inside.
- A reader command's span, duration and `CommandExecutedAsync` end when the reader closes (they ended when it opened);
  a failure while reading raises `CommandFailedAsync`.
- `AddXDataCommandInterceptor<T>()` after `AddXData(...)` keeps the builder's telemetry options.
- `GetPaginationAsync` issued while a page opens waits for its first row instead of answering an unknown total.
- A set of data values resolves its table type or array by the primitive; an ordering operator of a data value is
  rejected on either side of the comparison.

**Migration.** See MIGRATION (the SqlClient binder; SQLite attached databases).

### `IDataTransaction.OnCommitted`; the aggregate store signals after the outermost commit (Xpandables.Data, Xpandables.Events)

- `IDataTransaction` gains `void OnCommitted(Action callback)`: the callback runs once the transaction's work is
  committed — after its own commit, or after the outermost commit for a joined transaction, a savepoint or an ambient
  `TransactionScope` — and never when that work rolls back. A failing callback is traced and does not fail the commit.
- `AggregateStore` wakes the scheduler through it: joined to a caller's transaction (for example the request pipeline's),
  it signals after that transaction commits, and not at all when it rolls back; it used to signal before the outer
  commit. Outside a transaction nothing changes. Events are still marked committed at once.

**Migration.** A custom `IDataTransaction` implements `OnCommitted` (run the callback after the commit that makes the
work durable; throw `InvalidOperationException` once rolled back).

### Tombstones, business version in snapshots, one scope per publish (Xpandables.Events)

- Appending to a soft-deleted stream throws the new `EventStreamDeletedException` (`StreamId`); it used to continue the
  numbering after the hidden events (and a new aggregate reusing the id failed with a concurrency conflict). A hard delete
  frees the id.
- `Aggregate.BusinessVersion` is counted on append too (it only advanced during replay); snapshots store it
  (`ISnapshotEvent.BusinessVersion`, `IDataEventSnapshot.BusinessVersion`, a `BusinessVersion` column; `0`, unknown, makes
  the store replay the stream in full) and the store restores it.
- Without an ambient scope, `EventPublisherSubscriber` resolves all the consumers of one publish in one scope (new optional
  `IServiceScopeFactory` constructor parameter); each wrapper used to create its own. No scope is created when fewer than
  two of the wrappers resolve from DI (the dynamic registry's hold their consumers).
- `CompositeEventConsumerRegistry` orders the merged consumers most-derived first across both registries (the dynamic
  registry is polymorphic since E2c: consumers of a base type or an interface receive derived events).
- `AggregateStore` marks events committed and signals the scheduler after its transaction's `try`: a failure there no
  longer re-queues the committed integration events. A failing scheduler signal is logged as a warning (new optional
  `ILogger` constructor parameter) and the append succeeds: the scheduler's next poll delivers the events.
- Scheduler: the breaker counts a run only when nothing published; a failure outside an event's own handling records the
  run's failures and releases the unattempted events (and the next empty poll is no recovery); a half-open probe closes
  the breaker when anything published and reopens it otherwise.

**Migration.** See MIGRATION (the `BusinessVersion` column; tombstones).

### Scheduler health on first attempts; aggregate and state context (Xpandables.Events)

- Scheduler health and the circuit breaker count only first attempts (was: every claimed event): a poison event's
  retries no longer read as an outage; it is reported through parking. A run's failures are recorded in one call; an
  event counts as parked only when its failure matched its row. `CountParkedAsync` also counts pending rows at or over
  the limit. `SchedulerOptions.ClaimLease` must be positive (zero or negative throws `ArgumentOutOfRangeException`).
- `Aggregate.AppendVersioningEvent` throws `ArgumentException` for an event of another stream; `LoadFromHistory` no longer
  sorts the caller's array. `AggregateStateContext` sets its initial state without calling `CanTransitionTo`, the hooks or
  the events (a rejecting `CanTransitionTo` no longer breaks construction), and runs the hooks and events outside its
  lock (a pre-transition hook or handler that throws still vetoes the transition: the state changes after them). Events without metadata share `ReadOnlyDictionary<string, object?>.Empty`.
- The inbox reports `PROCESSING` when its suspending update matched no row; a failed savepoint rollback surfaces as an
  `AggregateException` holding the insert failure and the rollback failure; a PostgreSQL `23505`/`40001` on append is an
  `EventStreamConcurrencyException`.
- Scripts: the snapshot `(OwnerId, Sequence DESC)` index; `IX_EventDomain_StreamId` and `IX_*_Status_NextAttemptOn`
  dropped; on SQL Server non-clustered GUID keys and a unique clustered `Sequence` index on every table.

**Migration.** A custom `CanTransitionTo` relying on seeing the initial state: set it up in the constructor instead. See
MIGRATION for the index and key statements.

### Assembly scanning and open-generic built-in registrations removed (Xpandables.Handlers)

`AddXRequestHandlers(assemblies)`, `AddXPipelineBehaviors(assemblies)` and the parameterless `AddXExceptionBehavior()`,
`AddXAuthorizationBehavior()` and `AddXCachingBehavior()` are removed. Xpandables.Handlers now brings Xpandables.Generators:
each assembly declaring handlers gets `AddX{Assembly}Handlers(HandlerBehaviors)`.

**Why.** They discovered types or closed generics at run time (`[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`);
the library has no reflection path.

**Migration.** Call the generated `AddX{Assembly}Handlers(HandlerBehaviors.Exception | …)`, or the closed overloads
(`AddXExceptionBehavior<TRequest, TResponse>()` and the like) per request.

### A failed paged composition runs again on the next use (Xpandables.Handlers)

A paged request's pre-behaviors, and a paged authorization policy check, run on the first use of the result. When they
throw, the failure is no longer cached: the next pagination request or enumeration runs them again (and throws again).
A successful composition still runs once and is shared by every `WithStrategy` view. They receive a token linked from
the request's token and the token of that first use: cancelling the enumeration or pagination that started them now
cancels them (before, it only stopped waiting for them).

**Why.** The paged result is now built by `AsyncPagedEnumerable.Create(factory)` instead of a Handlers-only duplicate.

**Migration.** None, unless a pre-behavior has a side effect that must not repeat after it throws.

### Stream requests run their pre-behaviors; a missing stream handler fails at the call (Xpandables.Handlers)

| Before | After |
|---|---|
| `IPipelinePreBehavior<TRequest>` registered for an `IStreamRequest<T>` or `IStreamPagedRequest<T>` was never run | It runs before the handler: on the first `MoveNextAsync` of a stream, on the first `MoveNextAsync` or `GetPaginationAsync` of a paged stream |
| `CreateStreamAsync` resolved the handler on the first `MoveNextAsync`: a missing handler threw during enumeration | The handler and behaviors are resolved at the call: a missing handler throws `InvalidOperationException` from `CreateStreamAsync` (typed and untyped overloads), as `CreateStreamPagedAsync` already did |

**Why.** Pre-behaviors were registrable for every request shape but only the request pipeline ran them. Resolving a
stream's services lazily made the three shapes fail at different moments.

**Migration.** A pre-behavior registered for a stream request now runs; remove the registration if it was never
meant to. Code that caught a missing-handler exception around the enumeration catches it around the
`CreateStreamAsync` call.

### Default behavior order: authorization before caching, every shape ordered by type (Xpandables.Handlers)

| Before | After |
|---|---|
| `HandlerOptions.Default`: `ExceptionBehavior` 0, `CachingBehavior` 1, `AuthorizationBehavior` 2 (matched by simple name) | Exception behaviors 0, authorization behaviors 10, `ValidationBehavior` 20, caching behaviors 30, `DataUnitOfWorkBehavior` 40 |
| `StreamExceptionBehavior`, `PagedExceptionBehavior`, `StreamAuthorizationBehavior`, `PagedAuthorizationBehavior` unordered (registration order) | Ordered with their request counterparts (exception 0, authorization 10) |
| Custom `HandlerOptions` that did not list the built-ins ran them in registration order (caching could run before authorization) | A behavior the custom options do not match keeps its order from `HandlerOptions.Default` |
| `PipelineOrder` matched a behavior by simple type name only | `PipelineOrder.BehaviorType` matches a type or generic type definition; `PipelineName` is the fallback |
| `HandlerOptions.BehaviorOrders`, `PreBehaviorOrders`, `PostBehaviorOrders` and `PipelineOrder.PipelineName` were `required` | None is `required`; `PipelineName` is `string?` |

**Why.** The caching behavior ran outside the authorization behavior: once a response was cached, it was returned to
any caller, including an anonymous one, without authorization running. Name matching also ordered two unrelated
behaviors sharing a simple name, and `required` forced every `HandlerOptions` initializer to set all three
collections (CS9035) although each has a default.

**Migration.** Nothing to change unless the old order was relied on: a custom `HandlerOptions` that lists
`CachingBehavior` before `AuthorizationBehavior` keeps that order — swap them. Prefer
`new() { BehaviorType = typeof(MyBehavior<,>), Order = n }` to `PipelineName` for behaviors you can reference.

### `IRequestProvider` untyped members are obsolete (Xpandables.Handlers)

| Before | After |
|---|---|
| `Delegate? TryGetHandler(Type)`, `TryGetHandler<TResponse>(Type)`, `TryGetStreamHandler<TResponse>(Type)`, `TryGetStreamPagedHandler<TResponse>(Type)` | `[Obsolete]`; use `bool TryGetHandler<TResponse>(Type, out Func<IServiceProvider, IRequest<TResponse>, CancellationToken, ValueTask<TResponse>>?)` and the `TryGetStreamHandler` / `TryGetStreamPagedHandler` equivalents |

**Why.** The untyped members returned a `Delegate` every caller had to cast, and `TResponse` played no part in the
lookup. The typed members return the delegate the mediator invokes.

**Migration.** Call the typed overloads. A custom `IRequestProvider` keeps compiling: the typed members are default
interface members over the untyped ones; override them to skip the cast. Obsolete members stay until the next major
version.

### Authorization: an unauthenticated caller gets `AuthenticationException` (401); `PolicyName` is enforced (Xpandables.Handlers)

| Before | After |
|---|---|
| No principal, or a principal that is not authenticated → `UnauthorizedAccessException` (403 through `GetHttpStatusCode`) | `System.Security.Authentication.AuthenticationException` (401) |
| `IAuthorizedRequest.PolicyName` was ignored: the request ran | The policy is evaluated by the registered `IPipelinePolicyEvaluator`; no evaluator, or an evaluator returning `false` → `UnauthorizedAccessException` (403) |
| Stream and paged authorization threw at the call | Authentication and roles still throw when the pipeline is composed — at the call, or on the first `MoveNextAsync` (paged: or `GetPaginationAsync`) when the request has pre-behaviors; a policy is evaluated on the first `MoveNextAsync` (paged: or `GetPaginationAsync`) |

The missing-role case still throws `UnauthorizedAccessException` (403). Roles are checked before the policy. The four
authorization behaviors gain a constructor `(IPipelinePrincipalAccessor, IPipelinePolicyEvaluator? = null)`; the
one-parameter constructor stays.

**Why.** 401 means "who are you?" and 403 "you may not": the 10.1.0 status mapping of Xpandables.Net made the
unauthenticated case answer 403. The README promised that `PolicyName` was enforced while any caller passed; a
security check that silently passes must fail closed.

**Migration.** Catch or map `AuthenticationException` where `UnauthorizedAccessException` meant "not signed in". A
request that sets `PolicyName` needs an `IPipelinePolicyEvaluator` registration (in ASP.NET Core, a bridge to
`IAuthorizationService`), or it is now denied.

### Exception behaviors: cancellation is not routed, the handler's exception propagates, `ArgumentNullException` is routed (Xpandables.Handlers)

| Before | After |
|---|---|
| An `OperationCanceledException` of a cancelled request went to `IRequestHandlerException`, whose fallback became the response | It propagates: a cancelled request stays cancelled. An `OperationCanceledException` while the request's token is not cancelled (an inner timeout) is still routed |
| An exception thrown by the exception handler was wrapped: `AggregateException(handlerException, original)` | The handler's exception propagates unchanged; a handler that rethrows the original gets the original with its stack trace |
| `ArgumentNullException` bypassed the exception handler | It is routed like any other exception (the behavior's own argument checks still throw before the pipeline runs) |
| Stream/paged: without an exception handler, a failure at the call was deferred to the enumeration (the paged result then reported one item), and the original was rethrown with `throw exception;` (stack trace lost); a failing `GetAsyncEnumerator` was not recovered | Without an exception handler the behavior passes the handler's sequence through: a failure at the call throws at the call, the pagination is the source's, the stack trace is kept. With one, a failing `GetAsyncEnumerator` is recovered like a failing `MoveNextAsync` |
| `PagedExceptionBehavior` never disposed its source | Disposing its result disposes the source, once |

**Why.** A cancelled request answered with a fallback hid the cancellation from the caller. The `AggregateException`
turned a handler that translates an exception (for example into `KeyNotFoundException`, 404) into a 500. The
`ArgumentNullException` exclusion had no rationale.

**Migration.** Catch the handler's own exception type instead of `AggregateException`. An exception handler that
must see cancellations of the request cannot; handle them where the token is cancelled. An exception handler that
must not see `ArgumentNullException` rethrows it.

### Caching: keys are prefixed by the request type; failed results are not cached (Xpandables.Handlers)

| Before | After |
|---|---|
| Cache key = `request.CacheKey` | Cache key = `"{typeof(TRequest).FullName}:{request.CacheKey}"` |
| Every response was cached, including a failed `Result` | `ICacheableRequest.ShouldCache(object? response)` decides; by default a failed `System.Results.Result` is not cached |
| A `null` response was cached but never served (the handler ran again) | A `null` response is cached and served |
| Entries had no size: a cache with `MemoryCacheOptions.SizeLimit` threw on every write | Entries have `Size = 1` |

**Why.** Two request types with the same `CacheKey` served each other's responses (and could throw
`InvalidCastException`). A transient failure stayed cached for the whole expiration.

**Migration.** Entries written by 10.0.x are not found after the upgrade (they expire on their own). Code that read
the cache directly with `request.CacheKey` prefixes it with the request type's full name and a colon. Override
`ShouldCache` to cache failed results again.

### Registration: built-ins added once, open-generic built-ins marked `[RequiresDynamicCode]`, scanning table-driven (Xpandables.Handlers)

| Before | After |
|---|---|
| `AddXExceptionBehavior()` (and authorization, caching) called twice ran the behavior twice | A second call adds nothing (`TryAddEnumerable`) |
| The open-generic `AddXExceptionBehavior()`, `AddXAuthorizationBehavior()`, `AddXCachingBehavior()` compiled without warning under Native AOT, then threw at run time for a value-type response or item | They are `[RequiresDynamicCode]` (IL3050 in an AOT build). New closed, AOT-safe overloads: `AddXExceptionBehavior<TRequest>()`, `<TRequest, TResponse>()`, `AddXStreamExceptionBehavior<,>()`, `AddXStreamPagedExceptionBehavior<,>()`, the same four for authorization, `AddXCachingBehavior<TRequest>()`, `<TRequest, TResponse>()` |
| No typed registration of a stream or paged exception handler | `AddXStreamRequestHandlerException<TRequest, TResponse, THandler>()`, `AddXStreamPagedRequestHandlerException<TRequest, TResponse, THandler>()` |
| `AddXRequestHandlers`/`AddXPipelineBehaviors` scanned sealed classes only, registered the first matching handler interface of a class, and registered an open generic behavior as a malformed closed service | Every non-abstract class, every implemented interface; a generic behavior forwarding its type parameters is registered as an open generic; scanning twice adds no duplicate behavior |

**Why.** Under Native AOT the container cannot close an open generic over a value type: the application compiled and
published without a warning and failed on the first request. A duplicated registration silently doubled a
behavior.

**Migration.** In an AOT application, replace `AddXExceptionBehavior()` by the closed overloads per request (or the
generated `AddX{Assembly}Handlers(HandlerBehaviors.Exception)`). A non-sealed handler class is now found by scanning;
exclude it from the scanned assemblies if it must not be registered.

### Generated registration: one `AddX{Assembly}Handlers(HandlerBehaviors)` per assembly; no generated mediator (Xpandables.Handlers, Xpandables.Generators)

| Before | After |
|---|---|
| `System.Handlers.Generated.ServiceCollectionGeneratedHandlerExtensions.AddXHandlersGenerated()` (public, same name in every assembly) | `System.Handlers.Generated.{Assembly}HandlerRegistrations.AddX{Assembly}Handlers(this IServiceCollection, HandlerBehaviors behaviors = HandlerBehaviors.None)`; `{Assembly}` is the assembly name as an identifier (`My.App-2` → `MyApp2`) |
| `GeneratedMediator` and `GeneratedMediatorRegistration.AddMediator()` (public) | Not generated: register the runtime mediator with `AddXMediator()` (Native AOT compatible) |
| `AddXHandlersGenerated()` / `AddMediator()` | Not generated (no `[Obsolete]` forwarders): `AddX{Assembly}Handlers()` and `AddXMediator()` |
| Built-in behaviors registered only when their type was declared in the consumer's source, as open generics | Selected by the `HandlerBehaviors` flags and registered closed per request: exception for every request, authorization for `IAuthorizedRequest`, caching for void/response `ICacheableRequest` |
| Open-generic behaviors, records, stream/paged exception handlers and pre-behaviors of streams dropped; private nested handlers emitted (CS0122) | Open-generic behaviors closed per matching request; records handled; every shape registered; inaccessible types skipped with `XHG001` |
| `RequestPipelineCache<>`, `RequestPipelineCache<,>`, `StreamPipelineCache<,>`, `StreamPagedPipelineCache<,>` public (called by the generated mediator) | `internal` |
| Diagnostic `HNR001` (hidden) | Removed; `XHG001` (warning, inaccessible type), `XHG002` (warning, open-generic behavior matching no request), `XHG003` (info, request without a handler in the assembly) |

**Why.** Two assemblies using the generator produced two public classes with the same full name: a project referencing
both failed with CS0121. The generated mediator duplicated the runtime one without its ambient request scope. Under
Native AOT the open-generic built-in registrations fail for value-type responses, and dropped behaviors silently
changed the pipeline.

**Migration.** Replace `services.AddXHandlersGenerated()` by `services.AddX{Assembly}Handlers()` (IntelliSense lists it
under `System.Handlers.Generated`), and `services.AddMediator()` by `services.AddXMediator()`. Pass
`HandlerBehaviors.Exception | HandlerBehaviors.Authorization | HandlerBehaviors.Caching` instead of calling the
open-generic `AddX…Behavior()` methods in an AOT application. Code compiled against 10.0.x generated code that called a
`*PipelineCache` type must be recompiled with Xpandables.Generators 10.1.0.

### Compiled queries: a nullable argument bound to `null` matches `NULL`; arithmetic on a paging argument throws (Xpandables.Data)

| Before | After |
|---|---|
| `Where(p => p.ParentId == args.Value)` bound with `null` emitted `ParentId = @p` and matched no row | It emits `((ParentId = @p) OR (ParentId IS NULL AND @p IS NULL))` and matches the `NULL` rows, like the non-compiled `p.ParentId == null` |
| `Skip(args.Value1 + 1)` silently bound argument 2 (the markers of consecutive slots were consecutive integers) | `InvalidOperationException` naming the slot: the arithmetic ran on a placeholder |
| `Take(args.Value - 1)` wrapped to `int.MaxValue` and returned every row | `InvalidOperationException` |
| `DataQueryArgs.PagingMarker(i)` returned `int.MinValue + i` | It returns `int.MinValue + (i + 1) * 65536` |

A product of slots (`Skip((args.Page - 1) * args.Size)`) lands on an ordinary value and cannot be detected: use
`Page(args.Index, args.Size)` or pass the computed value as an argument.

**Why.** A compiled query must mean what the same query means uncompiled; a misbound paging argument returned the
wrong page without an error.

**Migration.** Compute paging values before binding and pass them as arguments. Code comparing marker values with
literals uses `DataQueryArgs.PagingMarker(i)` / `IsPagingMarker` instead.

### `DataSqlBuilderBase.AppendPaging` receives whether the statement is ordered (Xpandables.Data)

| Before | After |
|---|---|
| `protected abstract void AppendPaging(StringBuilder sql, string? skip, string? take)`; SQL Server and Oracle searched the statement text for `ORDER BY` | `protected abstract void AppendPaging(StringBuilder sql, string? skip, string? take, bool hasOrderBy)` |

**Why.** A subquery source containing `ORDER BY` suppressed the outer `ORDER BY (SELECT NULL)` (SQL Server) / `ORDER BY
NULL` (Oracle), producing invalid SQL; the search also copied the whole statement on every build.

**Migration.** A custom dialect adds the `bool hasOrderBy` parameter and uses it instead of searching the text.

### SQL functions and operators follow the C# meaning on every dialect (Xpandables.Data)

| Expression | Before | After |
|---|---|---|
| `a + b` on strings | arithmetic `+` (MySQL: numeric sum, every row matched; PostgreSQL: error; SQLite: 0) | `CONCAT` (SQL Server, PostgreSQL), `CONCAT_WS('', …)` (MySQL), `\|\|` (Oracle), `COALESCE(…, '') \|\| …` (SQLite); a `null` operand counts as empty, as in C# |
| `Math.Log(x)` | `LOG(x)`: base 10 on PostgreSQL and SQLite, invalid on Oracle | natural logarithm everywhere (`LN` on PostgreSQL, SQLite, Oracle) |
| `Math.Log10(x)`, `Math.Ceiling(x)` on Oracle | `LOG10`, `CEILING` (do not exist) | `LOG(10, x)`, `CEIL(x)` |
| `%`, `&`, `\|` on Oracle | invalid operators | `MOD`, `BITAND`, `a + b - BITAND(a, b)` |
| `.Millisecond`, `.Second` on PostgreSQL | 12.345 s → 12345 and 12.745 s → 13 | 345 and 12 |
| `x.Date == d` on SQLite | `date(x)` compared with a `yyyy-MM-dd HH:mm:ss` parameter: never equal | `datetime(date(x))` |
| `Contains`/`StartsWith`/`EndsWith` with no `StringComparison` on SQLite | `LIKE` (ignores case) | `instr`/`substr` (binary, like `=`) |
| … with `StringComparison.Ordinal` on SQL Server / MySQL | the column's collation (usually case-insensitive) | `COLLATE Latin1_General_100_BIN2` / `COLLATE utf8mb4_bin` |
| … with an `*IgnoreCase` comparison on Oracle | case-sensitive | `UPPER(col) LIKE UPPER(@p)` |
| A `DateTime` parameter on PostgreSQL | `DbType.DateTime` (timestamptz) for every kind: Npgsql rejected unspecified and local values | `timestamp` unless the value is UTC |

Without a `StringComparison`, string methods follow the database collation, as `==` does.

**Why.** The SQL computed something else than the C# expression — silently wrong results on some dialects, errors on
others.

**Migration.** Results change where they were wrong. A MySQL column that is not `utf8mb4` cannot use
`StringComparison.Ordinal` (collation mismatch); omit the comparison to use the column's collation.

### An expression is translated exactly or the builder throws (Xpandables.Data)

| Expression | Before | After |
|---|---|---|
| `Math.Round(x)`, `Math.Round(x, d)` | `ROUND` (half away from zero) while C# rounds half to even | `NotSupportedException`; write `Math.Round(x, MidpointRounding.AwayFromZero)` or `Math.Round(x, d, MidpointRounding.AwayFromZero)` |
| `Math.Round` with `ToEven`, `ToZero`, `ToNegativeInfinity`, `ToPositiveInfinity` | the mode was ignored | `NotSupportedException` |
| `s.IndexOf(v, start)`, `s.IndexOf(v, start, count)` | the start and count were ignored | `NotSupportedException` |
| `s.Trim('x', 'y')`, `TrimStart(…)`, `TrimEnd(…)` | the characters were ignored (white space trimmed) | the characters are trimmed; MySQL trims a single character only and throws for a set |
| `s.Contains(v, comparison)` with the comparison in a variable | the comparison was ignored | the variable is evaluated; a comparison read from a row throws |
| `e.Status.ToString() == "Active"` | compared the stored number with the text: never matched | compares the column with the enum value; a name the enum does not define matches no row |
| `SqlFunctions.Exists(text)` with `text` a variable or a computed value | written into the SQL | `NotSupportedException`: only a string literal is accepted |
| `DataSqlBuilderOptions` with `InClauseBatchSize` or `CollectionParameterThreshold` ≤ 0 | accepted, failed later | `OptionsValidationException` when resolved from the container; `ArgumentOutOfRangeException` from a builder constructor |

**Why.** A translation that drops part of the C# expression returns wrong rows without an error. `SqlFunctions.Exists`
writes its text into the SQL as is; a value computed at run time could come from input.

**Migration.** Add `MidpointRounding.AwayFromZero` to `Math.Round`; move an `IndexOf` start index into `Substring`;
pass the text of `SqlFunctions.Exists` as a literal, or use a subquery source for a value computed at run time.

### Predicates over different joined entities are combined in one lambda (Xpandables.Data)

`Where<TJoin>`, `OrWhere<TJoin>` and `WhereNot<TJoin>` no longer build a delegate type at run time, so they lose
`[RequiresDynamicCode]`. The combined predicate reuses the delegate type of one of the lambdas; two calls naming
different joined entities, for example `.Where<Order>((p, o) => …).Where<Category>((p, c) => …)`, now throw
`NotSupportedException`.

**Why.** Native AOT cannot create `Func<TData, TJoin1, TJoin2, bool>` from types known only at run time.

**Migration.** Write the condition in one lambda: `.Where<Order, Category>((p, o, c) => … && …)`.

### The mapper follows the builder's column rule and fails on rows it cannot map (Xpandables.Data)

| Situation | Before | After |
|---|---|---|
| A result column matches one property's `[Column]` name and another property's name | bound to the property of that name | bound to the property whose `[Column]` names it; a constructor parameter reads its property's `[Column]` first too |
| A `[NotMapped]` property named like a result column | set by the mapper | never bound, as the builder never selects it |
| A result type that receives no column (`QueryRawAsync<Dto>` with unrelated column names) | a default instance per row | `InvalidOperationException` |
| `NULL` for a non-nullable value-type constructor parameter | `NullReferenceException` | `InvalidCastException` naming the column and the parameter |
| A value that fails to convert (bad text, overflow, unknown enum name) | `FormatException`, `OverflowException` or `ArgumentException` | `InvalidCastException` with the original as `InnerException` |
| `DateTimeOffset` read from text without an offset | the host's local offset | UTC |

**Why.** A row mapped to the wrong property, or to an empty object, is wrong data without an error.

**Migration.** Catch `InvalidCastException` for conversion failures. A DTO that relied on an empty instance for an
unmatched query must select columns named after its properties.

### Repository reads and writes do what their names say (Xpandables.Data)

| Call | Before | After |
|---|---|---|
| `QueryRawAsync(sql, selector)` | a selector that looked translatable was ignored (columns mapped by name) | the selector always runs on the materialised entity |
| `InsertAsync<TIdentity>` | `(TIdentity)result`: `InvalidCastException` when the provider returned another integer type (SQLite `long`, MySQL `ulong`); MySQL emitted `RETURNING` (invalid); Oracle returned nothing | the key is converted to `TIdentity`; MySQL uses `SELECT LAST_INSERT_ID()`; Oracle reads an output parameter; no key → `InvalidOperationException` |
| `InsertAsync` / `BuildInsert*` | wrote `[Timestamp]` and `DatabaseGenerated(Computed)` columns (rejected by the database) | skips them |
| `QueryFirst*Async`, `QuerySingle*Async` | read the whole result set | request one row (First) or two (Single); a compiled query keeps its prepared SQL |
| `ExistsAsync` | `COUNT(*)` | `SELECT CASE WHEN EXISTS (…) THEN 1 ELSE 0 END` (a compiled query still counts) |
| `InsertAsync(IEnumerable<T>)` | one statement: failed over the database's parameter limit (SQL Server 2100) | split into statements within `MaxParametersPerCommand`/`MaxRowsPerInsert`; with no transaction of the caller's, several statements run in one the call owns, so a failure leaves no row behind |

**Why.** Each call returned or wrote something other than what it promises, or failed on ordinary input.

**Migration.** None for correct code. A caller that relied on `QuerySingleAsync` reading every row gets the same
exception on the second row. Oracle `BuildInsertBatch` emits `INSERT ALL … SELECT 1 FROM DUAL`.

### An interceptor that throws no longer fails the command (Xpandables.Data)

`DataRepository` runs every command between the `IDataCommandInterceptor` callbacks through one helper:

- an exception thrown by `CommandExecutingAsync`, `CommandExecutedAsync` or `CommandFailedAsync` is written to
  `System.Diagnostics.Trace` (without SQL text or parameter values) and ignored. Before, a throwing
  `CommandExecutedAsync` turned a successful command into a failure, called `CommandFailedAsync` for it and leaked the
  open reader;
- `CommandFailedAsync` receives `CancellationToken.None`, so a cancelled command is still reported;
- `new DataRepository<T>(scope, null)` throws `ArgumentNullException` (was `NullReferenceException`).

**Why.** Logging and telemetry observe a command; they must not decide its outcome.

**Migration.** An interceptor used to veto commands must throw from somewhere else (for example validate before
calling the repository). Listen to `Trace` to see interceptor failures.

### A connection string names its provider; `Provider=` no longer reaches the driver (Xpandables.Data)

`DataConnectionFactoryProvider` resolves the provider from the explicit invariant name, else from the connection
string's `Provider=` keyword, and removes that keyword from the string it hands to the driver (SqlClient, SQLite and
Npgsql reject it). A connection string with neither now throws `InvalidOperationException` instead of silently using
SQL Server's `Microsoft.Data.SqlClient`.

The DI methods that register the reflection-based mapper, repositories or unit of work
(`AddXDataSqlMapper()`, `AddXDataSqlServiceAccessor<TBuilder>()`, `AddXDataSqlServiceAccessorFor`,
`AddXDataRepository*<TData>`, `AddXDataUnitOfWork()`, `AddXDataRepositories(assemblies)`) carry both
`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`: a trimmed or Native AOT application now sees the warning at
the call site.

**Migration.** Add `Provider=Microsoft.Data.SqlClient` (or the right invariant name) to a SQL Server connection string
that had none, or pass the provider name to `GetFactory(name, provider)`.

### Abstractions-only dependencies; trimming requirements on the members that map rows (Xpandables.Data)

- The package references `Microsoft.Extensions.Configuration.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`,
  `Microsoft.Extensions.Options` and `Microsoft.Extensions.DependencyInjection.Abstractions` instead of the full
  `Microsoft.Extensions.Configuration` and `Microsoft.Extensions.Logging` packages. An application that used
  `ConfigurationBuilder`, `LoggerFactory` or `ServiceCollection` through Xpandables.Data must reference those packages.
- `DataRepository<TData>`, `DataUnitOfWork` and `DataUnitOfWorkFactory` lose their type-level `[RequiresUnreferencedCode]`
  and `[RequiresDynamicCode]`. The members that materialise rows through the reflection mapper carry them instead
  (`QueryAsync`, `QueryPagedAsync`, `QueryFirst*Async`, `QuerySingle*Async`, `QueryRawAsync<TResult>(sql)`,
  `QueryRawAsync(sql, selector)` and the compiled-query extensions), and the `TData` of `IDataRepository<TData>` and the
  `TResult` of those members require `DynamicallyAccessedMembers(PublicConstructors | PublicParameterlessConstructor |
  PublicProperties)`. Inserts, updates, deletes, counts, `ExistsAsync`, `ExecuteAsync` and
  `QueryRawAsync(sql, mapper)` no longer warn.

**Why.** The warnings now point at the calls that need reflection, not at every use of the repository.

**Migration.** A generic caller forwards the wider `DynamicallyAccessedMembers` on its own type parameters and
annotates (or suppresses with a justification) the members that call the mapping methods.

### Final-review corrections (Xpandables.Data)

| Situation | Before | After |
|---|---|---|
| A join after a self-join (`InnerJoin<Category>(…, "par").InnerJoin<Person>(…)`) | the second `ON` read the self-joined copy (`par.…`) | every join's first parameter is the root entity |
| Oracle, a placeholder used twice (null-aware slots, `Trim(chars)`, `\|`) | ODP.NET bound by position: ORA-01008 | `OracleCommand.BindByName` is set on every command |
| `Math.Round(double, MidpointRounding.AwayFromZero)` | translated, but MySQL and Oracle round floating-point values half to even and PostgreSQL rejects it | `NotSupportedException`; `decimal` only |
| COUNT of a DISTINCT expression or of GROUP BY (and paged totals using it) | SQL Server Msg 8155/8156, Oracle ORA-00933 | derived-table columns named `c0…`, table alias without `AS` |
| Oracle batch inserts | `INSERT ALL` of more than 999 target columns: ORA-24335 | `MaxParametersPerCommand` is 1000 on Oracle |
| `e.Status.ToString()` over a numeric column, other than `== "Name"` | compared the number's text | `NotSupportedException` |
| `x.Name + x.Value` with a `bool`, date, `double`, `decimal`, `Guid` or enum operand | SQL's formatting, not C#'s | `NotSupportedException` |
| `string.Concat(a, b)` (and interpolation over strings) | `CONCAT(…)`: NULL on MySQL for a null argument, error on Oracle for more than two | the dialect's null-as-empty concatenation, like `+` |

**Why.** Each returned wrong rows or failed on a supported dialect.

**Migration.** Round `double` values and format non-string values in C#; compare enum values rather than their text.

### `DataConnectionFactory` is backed by a `DbDataSource` (Xpandables.Data)

| Before | After |
|---|---|
| `CreateConnection` called `DbProviderFactory.CreateConnection()` and set `ConnectionString` | Connections come from `DbDataSource.CreateConnection()` / `OpenConnection(Async)` |
| `ConnectionString` returned the string given to the constructor | It returns `DataSource.ConnectionString`, which a provider may normalise |
| The factory was not disposable | It is `IDisposable`/`IAsyncDisposable`; it disposes a data source it built, never one it was given |

**Why.** `DbDataSource` is the BCL's connection factory (.NET 7+): providers attach pooling, type mapping and
authentication to it (`NpgsqlDataSource`), and a hand-rolled factory bypassed them.

**Migration.** None for most code. Pass your own data source with `new DataConnectionFactory(dataSource, dialect)`.
Compare connection strings through `DataSource.ConnectionString` rather than the text you configured.

### A transaction begun inside another joins it; default isolation is the provider's (Xpandables.Data)

| Before | After |
|---|---|
| `BeginTransaction(Async)` on a scope with an active transaction threw `InvalidOperationException` | It returns a participant of the active transaction: its commit does nothing; its rollback, or its disposal without a commit, marks the outer transaction rollback-only, and the outer commit then rolls back and throws `InvalidOperationException` |
| A participant could not exist | Joining with a specific isolation level different from the active one throws `InvalidOperationException` |
| `isolationLevel = IsolationLevel.ReadCommitted` on every `BeginTransaction(Async)` | `IsolationLevel.Unspecified`: the provider's default (SQL Server and PostgreSQL: read committed; MySQL: repeatable read; SQLite: serializable) |
| A second commit/rollback after completion threw `ObjectDisposedException` | `InvalidOperationException` naming the state (`committed` / `rolled back`) |

**Why.** A unit of work and a store both begin a transaction on the same scope (`DataUnitOfWorkBehavior` then
`AggregateStore`): the second threw, so they could not compose. An inner failure must never be committed by the outer.

**Migration.** Pass `IsolationLevel.ReadCommitted` explicitly where the old default mattered. Code that caught the
"already active" exception to detect nesting reads `IDataConnectionScope.HasActiveTransaction` instead.

### Inside a `TransactionScope`, `BeginTransaction` joins the ambient transaction (Xpandables.Data)

| Before | After |
|---|---|
| `BeginTransaction(Async)` inside a `TransactionScope` started a local transaction on an enlisted connection (SqlClient: `InvalidOperationException`) | It returns a handle of the ambient transaction: `Commit` does nothing (the scope's `Complete()` decides), `Rollback` rolls the ambient transaction back, `DbTransaction` throws |
| A batch insert inside a `TransactionScope` began its own transaction | It takes part in the ambient transaction |
| — | A handle disposed without a commit aborts the ambient transaction, like a rolled-back participant: `Complete()` can no longer commit the work it refused (disposing the scope throws `TransactionAbortedException`) |
| — | A connection opened before the `TransactionScope` is enlisted in it by `BeginTransaction(Async)`; a provider that cannot enlist (Microsoft.Data.Sqlite) throws `NotSupportedException` instead of running the commands outside the transaction |

**Why.** A connection opened inside a `TransactionScope` is enlisted in it; a local transaction on top conflicts with
the enlistment.

**Migration.** Call `Complete()` on the `TransactionScope` to commit; do not read `IDataTransaction.DbTransaction` in
that case.

### A DI-resolved unit of work shares the request's connection scope (Xpandables.Data)

| Before | After |
|---|---|
| `IDataUnitOfWork` from DI created its own connection scope; repositories injected in the same request used the container's scoped `IDataConnectionScope` — two connections, and writes outside the unit of work's transaction (SQLite: "database is locked") | `AddXDataUnitOfWork()` registers the unit of work over the DI scope's `IDataConnectionScope` (registered scoped when missing): the unit of work, injected repositories and `GetRepository<T>()` share one connection and one transaction |
| Disposing the unit of work disposed its scope | A unit of work never disposes a scope it borrows (new constructor `DataUnitOfWork(IDataConnectionScope, IDataSqlServiceAccessor, IDataCommandInterceptor?)`); the container disposes the scope, rolling back a transaction left open. The scope-factory constructor and `DataUnitOfWorkFactory` still own the scope they create |
| `AddXDataUnitOfWork()` also registered the logging interceptor (unresolvable without `ILoggerFactory`) | It registers no interceptor; add one explicitly |
| `new DataUnitOfWork(null!, accessor)` compiled | It is ambiguous: cast the `null` to the parameter type you mean |

**Why.** One request must use one connection; a unit of work that opened its own could not see — or roll back — what
injected repositories wrote.

**Migration.** Resolve repositories either way: they now share the unit of work's scope. Register
`AddXDataCommandInterceptor()` if you relied on `AddXDataUnitOfWork()` adding the logging interceptor.

### Interceptors form a chain: `AddXDataCommandInterceptor<T>` adds instead of replacing (Xpandables.Data)

| Before | After |
|---|---|
| `AddXDataCommandInterceptor<T>()` replaced the registered `IDataCommandInterceptor`: only the last one ran | Every interceptor added runs, in registration order, through a `DataCommandInterceptorChain` registered as the `IDataCommandInterceptor` |
| An interceptor that threw was traced by the repository | The chain logs it with `ILogger<DataCommandInterceptorChain>` (warning, EventId 10; a cancellation at Debug, EventId 11) and still runs the next interceptor |

**Why.** Logging, auditing and metrics are separate concerns; each needs its own interceptor.

**Migration.** Remove workarounds that combined interceptors by hand. An interceptor registered directly as
`IDataCommandInterceptor` (without `AddXDataCommandInterceptor`) becomes a member of the chain.

### Entities and raw-SQL results are data records: `[DataRecord]` (Xpandables.Data)

| Before | After |
|---|---|
| Any class with public properties was read and written by reflection (constructors, setters and attributes discovered at run time, setters compiled) | A type is read or written only when it is a data record: `[DataRecord]` on the type, or `[assembly: DataRecord(typeof(T))]`; the generator emits its metadata and row reader at build time |
| An undeclared entity or raw-SQL result type worked | It throws `InvalidOperationException`: `'T' is not a data record: mark it [DataRecord] or add [assembly: DataRecord(typeof(T))].` |
| A property of any type was a column unless `[NotMapped]` | A property whose type is not a column type is a build error (`XDR002`) unless `[NotMapped]` |

Projections (anonymous types, DTOs, scalars) need no declaration.

**Why.** Xpandables.Data is AOT-compliant by design: nothing about a type is discovered at run time, so the library
behaves the same whether or not the application is trimmed or published with Native AOT.

**Migration.** Mark each entity and each type read with `QueryRawAsync<T>(sql)` `[DataRecord]`; list types you do not
own with `[assembly: DataRecord(typeof(T))]`. Fix the `XDR001`–`XDR004` build errors the generator reports.

### Trimming and AOT annotations removed from the public API (Xpandables.Data)

Every `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` of Xpandables.Data is gone, with every
`[DynamicallyAccessedMembers]` except `PublicConstructors` on the implementation types handed to the DI container. This
reverses the D1 entry *Abstractions-only dependencies; trimming requirements on the members that map rows*.

**Why.** Nothing reflects over user types any more (see the entry above).

**Migration.** Callers: nothing to do; remove annotations and suppressions you added around Xpandables.Data calls.
Implementers of `IDataSqlMapper`, `IDataSqlBuilder`, `IDataRepository<TData>` or `IDataUnitOfWork` remove them from their
implementations too (mismatched annotations are trim warnings).

### `DataSqlBuilderBase.IsDatabaseGeneratedIdentity` takes the column metadata (Xpandables.Data)

| Before | After |
|---|---|
| `protected virtual bool IsDatabaseGeneratedIdentity(PropertyInfo property)` | `protected virtual bool IsDatabaseGeneratedIdentity(DataColumnMetadata column)` |

**Why.** The builder reads columns from the generated metadata, not from `PropertyInfo`.

**Migration.** Override the new signature; `column.PropertyName`, `column.ColumnName` and `column.Generation` replace the
`PropertyInfo` and its `[DatabaseGenerated]` attribute.

### Assembly scanning `AddXDataRepositories(lifetime, assemblies)` removed (Xpandables.Data)

| Before | After |
|---|---|
| `services.AddXDataRepositories(ServiceLifetime.Scoped, typeof(OrderRepository).Assembly)` | `services.AddXDataRepositoriesGenerated(ServiceLifetime.Scoped)`, generated in the assembly that declares the repositories |

The generated method registers each sealed, non-generic repository class under each of its repository interfaces with
`TryAdd`, as the scanning did. `AddXDataRepositories(lifetime, (interface, implementation)[])` is unchanged.

**Why.** Scanning enumerated assemblies and interfaces by reflection, which trimming cannot follow.

**Migration.** Call `AddXDataRepositoriesGenerated` from the assembly that declares the repositories (an assembly
that declares none has no such method).

### `IDataRepository<TData>` and `IDataSqlBuilder` gain update and delete by entity (Xpandables.Data)

New members: `IDataRepository<TData>.UpdateAsync(TData entity, CancellationToken)` and
`DeleteAsync(TData entity, CancellationToken)`, `IDataSqlBuilder.BuildUpdateByKey<TEntity>(TEntity)` and
`BuildDeleteByKey<TEntity>(TEntity)`, implemented by `DataRepository<TData>` and `DataSqlBuilderBase`. They match the
row by its keys and concurrency tokens and throw `DBConcurrencyException` when no row matches.

**Why.** Updating an entity by key with optimistic concurrency needed a hand-written predicate and updater.

**Migration.** A class implementing the interfaces directly implements the new members (forward to
`DataRepository<TData>` / `DataSqlBuilderBase`); classes deriving from them need nothing.

### Xpandables.Data depends on Xpandables.Generators, which is no longer a development dependency (Xpandables.Data, Xpandables.Generators)

Installing Xpandables.Data brings Xpandables.Generators with its analyzers, so `[DataRecord]` and `[DataQueryArgs]`
generation needs no second package. Xpandables.Generators is a normal dependency (`DevelopmentDependency` removed): a
project that references it passes it on to its own consumers.

**Why.** The library relies on generated code; its consumers must get the generator with it.

**Migration.** Remove an explicit Xpandables.Generators reference that only served Xpandables.Data (keep it to pin a
version). A project that referenced Xpandables.Generators and does not want its own consumers to get it adds
`PrivateAssets="all"` to that reference.

### A selector with an entity inside `new { … }` is evaluated on the client (Xpandables.Data)

`Select(o => new { Order = o, o.Id })` was classified as translatable, and the SQL builder then failed on the entity
argument. Such a selector is now evaluated on the client — all entity columns are selected and the selector runs on the
materialised entity — as a member initializer with an entity argument already was.

### `DataSqlBuilderBase` removed: one translator, `DataSqlBuilder`, over a `SqlDialectDefinition` (Xpandables.Data)

| Before | After |
|---|---|
| `public abstract class DataSqlBuilderBase : IDataSqlBuilder`, with about 70 protected virtual members (`TranslateConcat`, `AppendPaging`, `TranslateBinaryExpression`, `BuildSelectColumns`, `CreateSqlParameter`, …) | `public class DataSqlBuilder : IDataSqlBuilder`, with no virtual or protected member, constructed from a `SqlDialectDefinition` |
| `class MyBuilder : DataSqlBuilderBase { protected override … }` | `class MyDialect : SqlServerDialect { public override … }` then `new DataSqlBuilder(new MyDialect(), options)` |
| `MsDataSqlBuilder`, `PostgreDataSqlBuilder`, `MyDataSqlBuilder`, `OracleDataSqlBuilder`, `LiteDataSqlBuilder` derive from `DataSqlBuilderBase` | They derive from `DataSqlBuilder` (same constructors) |
| `protected DataSqlBuilderOptions Options` | `public DataSqlBuilderOptions Options`, and `public SqlDialectDefinition Definition` |
| `protected virtual bool IsDatabaseGeneratedIdentity(DataColumnMetadata)` | None: the identity is the column marked `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]` |
| `DataQuerySource.Render(DataSqlBuilderBase, List<SqlParameter>)` (protected, not overridable outside the assembly) | Internal |

The dialect's data (`ParameterPrefix`, `MaxParametersPerCommand`, `MaxRowsPerInsert`, `MaxInClauseValues`,
`TrueLiteral`/`FalseLiteral`, `LimitKeyword`, `LimitBeforeColumns`, `ExistsFromClause`, `SupportsRightAndFullJoins`,
`EmptyStringIsNull`) and its hooks (`QuoteIdentifier`, `WritePaging`, `WriteInsertWithIdentity`, `WriteInsertBatch`,
`WriteConcat`, `WriteLength`, `WriteSubstring`, `WriteIndexOf`, `WriteTrim`, `WriteLike`, `EscapeLikePattern`,
`WriteDatePart`, `WriteDateTruncate`, `WriteDateAdd`, `WriteMathFunction`, `WriteModulo`, `WriteBitwise`,
`WriteCollectionMembership`, `EscapeStringLiteral`) are virtual members of `SqlDialectDefinition`. The built-ins are
`SqlServerDialect`, `PostgreSqlDialect`, `MySqlDialect`, `OracleDialect` and `SqliteDialect` (shared instances
`SqlDialectDefinition.SqlServer`, `.PostgreSql`, `.MySql`, `.Oracle`, `.Sqlite`). A hook writes into a `SqlWriter` and
receives its operands as `SqlFragment`s.

**Why.** Every dialect was a subclass that could override any step of translation, so a small dialect change meant
inheriting 3,700 lines and their protected surface, and an override of `BuildSelect(query)` was bypassed by `First`,
`Single`, `Exists` and paging. Each translation step also returned a string that its caller copied into a larger one:
build time grew with the square of the expression depth. The translator is now fixed, a dialect is data plus a few
hooks, and every statement is written once into one buffer.

**Migration.** Replace the subclass by a definition: derive from the built-in closest to your database, override the
hooks you overrode (see the table in [MIGRATION.md](./MIGRATION.md)), and register `new DataSqlBuilder(definition,
options)` as the `IDataSqlBuilder`. Overrides of translator internals (expression visiting, bindings, SET clauses) have
no replacement by design. Code that only constructs the named builders, or casts them to `IDataSqlBuilder`, is
unchanged; code that cast to `DataSqlBuilderBase` casts to `DataSqlBuilder`.

### Parameter names follow the SQL text (Xpandables.Data)

A parameter is named when its placeholder is written, so `@p0`, `@p1`… appear in the order of the SQL text. Paging
values, `TOP`, INSERT values and output parameters keep the names they had. The only statements whose names change are
those where a dialect writes a later-translated operand first and both operands carry parameters: SQL Server `TOP (@p)`
from a compiled-query slot together with a projection holding constants, and `CHARINDEX`/`LOCATE`/`DATEADD`/`TRIM(c FROM
x)` over operands that both carry parameters.

**Migration.** None for code that binds the returned `SqlQueryResult.Parameters`. A test that pins parameter names of
such a statement updates its expected text.

### `DataSqlBuilderOptions.UseRelationalNullSemantics` replaced by `NullSemantics` (Xpandables.Data)

| Before | After |
|---|---|
| `options.UseRelationalNullSemantics = false` (default) | `options.NullSemantics = NullSemantics.Relational` (default) |
| `options.UseRelationalNullSemantics = true` | `options.NullSemantics = NullSemantics.CSharp` |

**Why.** The flag's name said the opposite of its effect: `true` expanded comparisons so that NULL behaves as in C#
(Entity Framework Core's default), not as SQL's three-valued logic. The enum names the behaviour it selects.

**Migration.** Replace `UseRelationalNullSemantics = true` by `NullSemantics = NullSemantics.CSharp`; remove
`UseRelationalNullSemantics = false`.

### Nullable enum names follow C# under `NullSemantics.CSharp` (Xpandables.Data)

Under `NullSemantics.CSharp`, a nullable enum compared through `ToString()` matches what C# returns (a null
`Nullable<T>.ToString()` is `""`): `== ""` is `IS NULL`, `!= ""` is `IS NOT NULL`, and `!= "Active"` keeps the NULL rows
(`(Status <> @p) OR Status IS NULL`). Under the default `Relational` semantics the SQL is unchanged.

**Migration.** None, unless a query relied on `!= "Name"` dropping NULL rows under `CSharp` semantics: add
`&& e.Status != null`.

### A nullable enum on a text column is bound by name (Xpandables.Data)

A property such as `[Column(TypeName = "varchar(20)")] Status? Status` was bound as the enum's number in predicates,
INSERT and UPDATE (the non-nullable form was already bound by name, as documented). It is now bound by name too.

**Why.** A text column stores the name: that is what `Enum.Parse` reads back and what anyone querying the table sees.

**Migration.** Rows written by earlier 10.1.0 builds may hold the number as text (`'1'`) in such a column; they are
still read correctly, but name comparisons do not match them. Rewrite them once, for example
`UPDATE t SET Status = 'Active' WHERE Status = '1'`.

### Oracle: comparisons with `""` follow C# (Xpandables.Data)

Oracle reads `''` as NULL, so `col = ''` never matched and `Contains("")` returned no row. On Oracle, `== ""` and
`string.Equals(col, "")` are now `IS NULL`, `!= ""` is `IS NOT NULL`, `Contains("")`/`StartsWith("")`/`EndsWith("")` are
`IS NOT NULL`, `string.IsNullOrEmpty(col)` is `col IS NULL` and `string.IsNullOrWhiteSpace(col)` is
`col IS NULL OR TRIM(col) IS NULL`. Other dialects are unchanged.

**Migration.** None; results now match the C# predicate. An empty string passed through a compiled-query argument is
still a parameter, which Oracle compares as NULL.

### `DataQueryBuilder<TData>` is immutable (Xpandables.Data)

Every method returns a new builder and leaves the one it was called on unchanged. `Having` called twice combines the
two predicates with `AND` instead of keeping the last one. Predicates over different joined entities are combined when
the query is built, in any order; two lambdas whose joined types cannot share one parameter list
(`.Where<A>(…).Where<B>(…)`) throw `NotSupportedException` at `Build()`/`Select` instead of at the second `Where`.

**Why.** A base query kept in a field and branched per request leaked one branch's joins, ordering, paging and
predicates into the next.

**Migration.** Use the returned builder: `query = query.Where(…)` instead of `query.Where(…);`. A statement that drops
the result now changes nothing — a dropped tenant or authorization filter would silently widen the query — so the build
reports each one as warning `XDQ004` (Xpandables.Generators, which comes with Xpandables.Data); fix every occurrence.
Build the single `HAVING` you want if the old "last one wins" was relied on.

### Compiled-query slot nullability comes from the generator (Xpandables.Data)

`DataQueryArgs.Register<TArgs>(placeholder, string[] slotNames, bool[] nullableSlots)` is added, and the
`[DataQueryArgs]` generator calls it with each slot's nullability (a `Nullable<T>`, or a reference type annotated `?` or
oblivious). A non-nullable reference slot of a generated type is compared with a plain `=` in every application, trimmed
or not; the builder no longer reads `NullabilityInfoContext` or its `AppContext` switch. Types registered with
`Register(placeholder, slotNames)`, and the generic `DataQueryArgs<T1…>` holders, keep treating reference slots as
nullable.

**Migration.** None. Rebuild the assembly that declares `[DataQueryArgs]` types so that the generator emits the new call.

### A wrapper value is converted only when it is a data value: `[DataValue]` (Xpandables.Data)

Before, `SqlParameterBinder` looked for a public `op_Implicit` to an ADO.NET type on any parameter value it did not
recognise and called it through reflection. That lookup is gone. A value object is declared `[DataValue]` (or
`[assembly: DataValue(typeof(T))]` for a type you do not own) and the generator registers its conversions with
`DataValues`; any other value reaches the provider unchanged.

```csharp
// Before: converted by reflection over op_Implicit
public readonly record struct OrderId(Guid Value) { public static implicit operator Guid(OrderId id) => id.Value; }

// After
[DataValue]
public readonly record struct OrderId(Guid Value);
```

**Why.** The reflection could not be trimmed or compiled ahead of time safely, and was silently skipped when the
trimmer removed the operator. A data value is now also a column type, a predicate operand and a result type.

**Migration.** Mark each wrapper type `[DataValue]`; it needs a public one-parameter constructor (or a static
`From`/`Create`) and a public property of that parameter's type. The build reports `XDV001`–`XDV003` for a type that
does not fit.

### A data value property is a column; `DataColumnMetadata.ClrType` is its primitive (Xpandables.Data)

`DataColumnMetadata` gains `Type? ValueType` (the declared value-object type, `null` for other columns). For a
value-object column `ClrType` is the primitive (`Guid` for `OrderId`, `int?` for `CustomerKey?`).

**Migration.** Code that reads `ClrType` to find the property type reads `ValueType ?? ClrType`.

### Generated columns are read back into the entity (Xpandables.Data)

`InsertAsync(entity)` now sets every database-generated column on the entity (identity, `[DatabaseGenerated(Computed)]`,
`[Timestamp]`), and `UpdateAsync(entity)` the computed columns and the row version, in the same round trip: `OUTPUT
INSERTED` on SQL Server, `RETURNING` on PostgreSQL and SQLite, `RETURNING … INTO` output parameters on Oracle, a second
`SELECT` on MySQL. An update that returns no row throws `DBConcurrencyException`, as before. The statement of a record
with a generated column changes accordingly (interceptors see a `Reader` operation, or `NonQuery` with output
parameters on Oracle); a record without one gets the same SQL as before. `InsertAsync(entity)` returns 1 on the
read-back path; `InsertAsync<TIdentity>(entity)` returns the identity and also sets it on the entity.

**Why.** A `[Timestamp]` entity could not be updated twice without reading it again, and computed values stayed stale.

**Migration.** Copy the entity first if you need its values from before the write. SQL Server rejects `OUTPUT` without
`INTO` on a table with an enabled trigger: such a table cannot use insert or update by entity with generated columns.

### `SqlIdentityInsert` and `WriteInsertWithIdentity` replaced by the returning hooks (Xpandables.Data)

| Before | After |
|---|---|
| `SqlDialectDefinition.WriteInsertWithIdentity(SqlWriter, SqlIdentityInsert)` | `WriteInsertReturning(SqlWriter, SqlInsertReturning)` and `WriteUpdateReturning(SqlWriter, SqlUpdateReturning)` |
| `SqlIdentityInsert(Table, Columns, Values, IdentityColumn, IdentityType)` | `SqlInsertReturning(table, columns, values, returned, identityColumn, keyCondition)` with `SqlReturnedColumn(Name, ClrType)` |
| — | `SqlQueryResult.GeneratedColumns`: the metadata index of each returned column |
| `BuildInsertWithIdentity` text ending with `; ` (or `; SELECT LAST_INSERT_ID();`) | The statement `BuildInsert` writes, returning every generated column |

**Why.** The identity insert returned one column; the read-back returns all of them, after inserts and updates.

**Migration.** A definition deriving from a built-in dialect needs nothing. A definition deriving from
`SqlDialectDefinition` directly for another database overrides both hooks (the defaults write SQL Server's form and
throw `NotSupportedException` for another `SqlDialect`); `WriteReturnedColumns` writes the column list. A dialect
that selects the inserted row again (as MySQL does) sets `SelectsInsertedRowByKey`: a record with neither identity nor
key is then inserted without reading back.

### Custom-dialect API: `IsLiteralZero`, public `SqlWriter` constructor and `Literal`, public `CreateParameter` (Xpandables.Data)

`SqlFragment.IsZero` is renamed `IsLiteralZero`. `SqlWriter` gains a public constructor `SqlWriter(SqlDialectDefinition)`
and a public `Literal(string)`, so a hook can be tested alone; `SqlValueSet.CreateParameter(name, value)` is public, so
a custom `WriteCollectionMembership` can bind each value like the column. `SqlServerDialect.WritePaging` writes a take
without a skip (`OFFSET 0 ROWS FETCH NEXT n ROWS ONLY`) for a subclass that turns `LimitBeforeColumns` off.

**Migration.** Rename `IsZero` to `IsLiteralZero`.

### `DataRecordMetadata<T>` gains `SetValue` (Xpandables.Data)

`DataRecordMetadata<T>.SetValue(T record, int column, object? value)` (abstract) and
`DataRecordMetadata.SetValueObject(object, int, object?)` set a database-generated column; the generator implements
them, and `DataRecordValue.Convert<T>(object?)` converts the value as a column read does.

**Migration.** Metadata written by hand implements `SetValue` (a generated column's assignment, or nothing).

### Shapes the translator used to get wrong now throw or follow C# (Xpandables.Data)

- `"abc".Contains(o.Code)` (and `StartsWith`/`EndsWith` with the column as the argument) throws
  `NotSupportedException`; it was translated as the reverse test.
- A comparison through an operator a data value defines (`o.Rank > rank`) throws `NotSupportedException`: compare the
  value property (`o.Rank.Value > rank.Value`).
- `Page(pageIndex, pageSize)` whose offset overflows `int` throws `ArgumentOutOfRangeException` (argument slots:
  `OverflowException` at bind).
- Evaluating a captured value that reads a member on `null` throws `InvalidOperationException` naming the expression
  (the `NullReferenceException` is its inner exception).
- `IndexOf("")` is `0` on every dialect; on Oracle `Length` is `COALESCE(LENGTH(x), 0)` and an empty string in a set is
  tested with `IS NULL`.

**Migration.** Write `o.Code.Contains("abc")` for the column test, or `SqlFunctions.Like` for a pattern; compare value
properties; validate paging input.

### New build diagnostics; generated class names escape `_` (Xpandables.Generators)

`XDV001`–`XDV003` (errors) report a `[DataValue]` type without a single scalar value, with a primitive that is not a
column type, or that cannot be a data value. `XDR005` (warning) reports a database-generated column without a setter:
it is not refreshed after writes. `XDR006` (error) reports two properties mapped to one column. A struct record with
`required` members and no `[SetsRequiredMembers]` constructor now reports `XDR003`. The generated metadata class of a
record whose name contains `_` is renamed (`_` is doubled so `A.B_C` and `A_B.C` no longer collide); generated code is
internal, so only reflection over those names is affected.

**Migration.** Give the generated column a setter (an `init` or private setter is enough), rename one of the two
properties or columns, fix the value-object shape.

## 10.0.15

### `IDataSpecification` and friends renamed to `IDataQuery`

| Before | After |
|---|---|
| `IDataSpecification<TData, TResult>` | `IDataQuery<TData, TResult>` |
| `DataSpecification<TData, TResult>` | `DataQuery<TData, TResult>` |
| `DataSpecification.For<T>()` | `DataQuery.For<T>()` |
| `DataSpecificationBuilder<TData>` | `DataQueryBuilder<TData>` |
| `IJoinSpecification` | `IJoinClause` |
| `OrderSpecification` | `OrderClause` |

Parameters named `specification` on `IDataRepository<TData>` and `IDataSqlBuilder` are now named
`query`; named arguments must follow.

**Why.** The Specification pattern names a composable predicate — `IsSatisfiedBy`, `And`, `Or` —
which is exactly what `ISpecification<T>` in `System.Validations` is. `IDataSpecification` carried a
projection, joins, grouping, ordering and paging: a query object. Two "Specification"s with two
meanings in one solution invited confusion; the query object now says what it is.

**Migration.** A find-and-replace of the identifiers above is sufficient; no behaviour changed.

### `Xpandables.Handlers.Generators` is now `Xpandables.Generators`

The analyzer package was renamed; it now carries every Xpandables source generator (handlers
registration and mediator, `[DataQueryArgs]` argument types).

**Migration.** Replace the package reference:

```xml
<PackageReference Include="Xpandables.Generators" Version="..." PrivateAssets="all" />
```

The generated code, hint names and `AddXHandlersGenerated()` are unchanged.

### `DataQuery.For<T>(string source)` is now `For<T>(DataQuerySource source)`

| Before | After |
|---|---|
| `For<T>("vw_Active")` | `For<T>(DataQuerySource.Table("vw_Active"))` |
| `For<T>("reporting.vw_Active")` (never worked: quoted as one name) | `For<T>(DataQuerySource.Table("vw_Active", schema: "reporting"))` |
| `For<T>("dbo.GetOrders(" + id + ")")` (never worked, and unparameterised) | `For<T>(DataQuerySource.Raw($"dbo.GetOrders({id})"))` |
| `For<T>("SELECT * FROM Products WHERE Region = 'EU'")` | `For<T>(DataQuerySource.Subquery($"SELECT * FROM Products WHERE Region = {region}"))` |
| — | `For<T>(DataQuerySource.Subquery(innerQuery))` |

`IDataQuery.Source` is a `DataQuerySource?` rather than a `string?`, and custom
`DataSqlBuilderBase` subclasses that rendered the FROM clause themselves call `source.Render(this,
parameters)`.

**Why.** A string cannot say whether it is a name, a function call or a query, so the builder
guessed from the text and quoted everything that did not contain `SELECT` — producing invalid SQL
for a function, a schema-qualified name or a table hint, and a false positive for a view named
`SelectedItems`. It also inserted the caller's text unparameterised, which is why the API carried an
SQL-injection warning. Each `DataQuerySource` factory states the intent, and the two that accept
text take a `FormattableString` whose values become parameters.

### `DataSqlBuilderBase.AppendPaging` takes rendered operands

`protected abstract void AppendPaging(StringBuilder sql, int? skip, int? take)` became
`AppendPaging(StringBuilder sql, string? skip, string? take)`. Each operand is either the literal
(`"20"`) or a parameter reference (`"@p2"`) when a compiled query supplies the value at execution
time; `IsZeroPagingValue(operand)` replaces the `skip.Value > 0` test.

**Why.** Paging values of a compiled query are bound per execution, so the SQL has to carry a
placeholder there. Rendering in the base class keeps the placeholder logic in one place; a dialect
only splices the operand into its clause.

**Migration.** Change the override's parameter types, replace `skip.Value` / `take.Value` by the
strings, and `skip.Value > 0` by `!IsZeroPagingValue(skip)`. The five built-in dialects are updated.

## 11.1.0

### Paged LINQ operators dropped the `Paged` suffix

Every operator on `IAsyncPagedEnumerable<T>` in `System.Linq` was renamed to its BCL name:
`SelectPaged` → `Select`, `WherePaged` → `Where`, `OrderByPaged` → `OrderBy`, and so on for the whole
set. The `PagedAsync` suffix is gone too — asynchronous selectors are now overloads of the same name,
exactly as in `System.Linq.AsyncEnumerable`.

**Why.** With a suffix, the natural call — `source.Where(...)` — bound to the BCL operator and returned
`IAsyncEnumerable<T>`, silently dropping the pagination metadata. Nothing warned about it; you had to
remember the suffix at every call. Sharing the BCL names makes the paged overload win on the receiver
conversion, so a chain stays paged by default and the failure mode disappears.

**What to do.** Delete the suffix at every call site:

```csharp
// before
var result = source.WherePaged(x => x.Active).SelectPaged(x => x.Name);

// after — same behaviour, still IAsyncPagedEnumerable<T>
var result = source.Where(x => x.Active).Select(x => x.Name);
```

### `Cast` and `OfType` take one type argument

`CastPaged<TSource, TResult>()` and `OfTypePaged<TSource, TResult>()` became `Cast<TResult>()` and
`OfType<TResult>()`, matching the BCL. The source element type is no longer written out — it binds
through the covariance of `IAsyncPagedEnumerable<T>`.

```csharp
// before
var ints = source.CastPaged<object, int>();

// after
var ints = source.Cast<int>();
```

### Three non-BCL overloads were removed

They collided with the BCL-shaped overloads under lambda type inference, making ordinary calls
ambiguous rather than merely different:

| Removed | Use instead |
| --- | --- |
| `Select(Func<T, ValueTask<TResult>>)` | `Select(Func<T, CancellationToken, ValueTask<TResult>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` |

```csharp
// before
var names = source.SelectPagedAsync(async x => await LoadNameAsync(x));

// after — the token is now an explicit parameter
var names = source.Select(async (Order x, CancellationToken ct) => await LoadNameAsync(x, ct));
```

### `OrderBy` and `OrderByDescending` return `IOrderedAsyncPagedEnumerable<T>`

The return type narrowed from `IAsyncPagedEnumerable<T>` so that `ThenBy`/`ThenByDescending` can
compose. Assignments to `IAsyncPagedEnumerable<T>` keep working; explicit `var` declarations now infer
the ordered interface.

Ordering is also **stable** now. It previously used `List<T>.Sort`, which is unstable, so elements with
equal keys could come back in any order. Equal keys now keep their source order — which is what makes a
subordinate `ThenBy` key refine the ordering rather than replace it.

## 11.0.0

Package validation reports **no public API breaks** between 10.0.10 and 11.0.0: every entry below is a
behavioural change behind an unchanged signature. Source and binary compatibility are preserved.

### A column holding a serialized collection or object no longer maps to a composite property

`DataSqlMapper` used to do two things to make a composite target work:

- split a text column on commas to fill a collection property, and
- deserialize any value that merely *started* with `{` or `[` into the target type, inside a `catch { }`.

Both silently corrupted ordinary text. A `Description` column reading `Red, green` became a two-element
collection; a comment beginning `{` was fed to a deserializer and, when that failed, swallowed.

Such a conversion now throws `InvalidCastException` with a message naming the source and target types and
pointing at the fix.

**What to do.** Map the column to a `string` property and deserialize it yourself:

```csharp
// before — relied on the implicit split/deserialize
public IReadOnlyList<string> Tags { get; set; }

// after — explicit, and it cannot misread a text column
public string TagsJson { get; set; }
public IReadOnlyList<string> Tags => JsonSerializer.Deserialize<List<string>>(TagsJson) ?? [];
```

### Pipeline behaviors of equal order now run in registration order

`RequestPipelineCache`, `StreamPipelineCache` and `StreamPagedPipelineCache` sorted behaviors with
`Array.Sort(T[], Comparison<T>)`, which is an unstable introsort. Behaviors sharing an order — including
every behavior with no configured order at all, which all compared equal at `int.MaxValue` — were left in
an arbitrary sequence that depended on how many were registered.

Ordering is now stable: behaviors sharing an order keep the order they were registered in.

**What to do.** Nothing, unless a pipeline depended on the previous arbitrary sequence. If two behaviors
must run in a particular relative order, give them explicit `Order` values in `HandlerOptions` rather than
relying on either the old behaviour or the new one.

### A null builder throws `ArgumentNullException` instead of `NullReferenceException`

The fluent `RestRequestBuilder` extension methods now validate their `builder` and `parameters` arguments.
Code that passed null and caught `NullReferenceException` must catch `ArgumentNullException` instead.

### `System.AsyncPaged` no longer exposes internals to `Xpandables.Data`

`InternalExtensions` — a 758-line near-copy of `ObjectExtensions` from `System.Net` — was dead inside
`System.AsyncPaged` after the cursor rework, surviving only to serve `System.Data` through
`InternalsVisibleTo("Xpandables.Data")`. Both the file and the `InternalsVisibleTo` are gone;
`Xpandables.AsyncPaged` has no internal consumers and takes no new dependency.

This is only observable to a fork that relied on that back-channel.

### Behavioural notes that are not breaking changes

- `DataSqlMapper` now resolves constructors, ordinals and property setters once per reader instead of once
  per row, and invalidates that plan when the reader's column shape changes (`NextResult`, or a provider
  such as Npgsql reusing one reader object across commands). Results are unchanged.
- The pipeline caches skip building the behavior chain entirely when no behaviors are registered, and skip
  the `HandlerOptions` lookup when nothing can be reordered.
