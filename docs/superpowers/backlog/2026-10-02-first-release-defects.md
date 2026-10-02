# Possible code defects found while documenting the first release

While the READMEs and code comments for 10.1.0 were rewritten and verified against the code (2026-10-02), the verifiers
reported these places where the code, not the documentation, looks wrong. Nothing here was changed: the READMEs
and XML docs describe the current behaviour. Each item still needs triage (confirm, fix with a test, or rule it by design).

## System.Net

1. System.Net/LazyResolved.cs:28-30: `Lazy<T>(provider.GetRequiredService<T>())` resolves T eagerly when LazyResolved<T> is constructed, so Lazy<T> defers nothing, IsValueCreated is true at once, and a missing registration throws when Lazy<T> is resolved. That defeats the purpose of a lazy service (breaking cycles, avoiding costly construction). A fix would pass a factory, `Lazy<T>(() => provider.GetRequiredService<T>())`. The [DynamicallyAccessedMembers(PublicParameterlessConstructor)] on T is also unneeded.
2. System.Net/DependencyInjection/IServiceDecoratorExtensions.cs:~305-317 (GetServiceDescriptors/GetInstance/WithFactory): (a) a keyed registration of the service type is matched. WithFactory rebuilds it as a non-keyed ServiceDescriptor.Describe. At resolution GetInstance reads descriptor.ImplementationInstance on a keyed descriptor, which throws InvalidOperationException. The keyed service is lost and a throwing non-keyed one is added. (b) With an open generic serviceType, an open generic registration (ServiceType == IHandler<>) also matches, because IsGenericType is true and GetGenericTypeDefinition() returns itself. It is replaced by a factory registration for an open generic service type, which ServiceProvider rejects at build (ArgumentException). (c) An open generic decorator type can never be built: ActivatorUtilities.CreateInstance is called on the open type.
3. System.Net/DependencyInjection/IServiceDecoratorExtensions.cs GetInstance: when the original descriptor has an ImplementationType, the wrapped instance comes from ActivatorUtilities.GetServiceOrCreateInstance inside a factory, so the container never tracks or disposes it. An IDisposable/IAsyncDisposable wrapped service leaks.
4. System.Net/Collections/ElementCollectionExtensions.cs:41 ToJsonString is declared on IEnumerable<ElementEntry> but serializes with ElementCollectionContext.Default.ElementCollection through JsonSerializer.Serialize(object, JsonTypeInfo). Any source that is not an ElementCollection (an array, a List) fails at runtime with a cast failure inside System.Text.Json.
5. System.Net/Results/Result.cs:~300 ToResult<TValue>() assigns the same Errors/Headers/Extensions ElementCollection instances to the new result. Map/Bind/SelectMany on failure and Try<TResult> with a ResultException therefore return results that alias the original's mutable collections, and a later With* on either mutates both.
6. System.Net/Results/Result.cs: StatusCode, Title, Detail, Location, Headers and Extensions have internal setters without [JsonInclude]. ResultJsonContext (or any context) therefore cannot deserialize them: a round-tripped failure Result reads back as 200 OK with only Errors (and Value on Result<TValue>).
7. System.Net/TextCryptography.cs:~248 IsCryptographyFailure does not include CryptographicException. Decrypting with a wrong key or salt (padding failure) escapes unwrapped, while every other failure is wrapped in InvalidOperationException, which is inconsistent. Separately, by design the CBC IV is derived from key+salt (deterministic encryption, no MAC), so equal plaintexts give equal ciphertexts and the ciphertext is malleable. Worth a security review.
8. System.Net/Collections/HttpHeadersExtensions.cs:46 `collection.Add(header.Key, [.. header.Value])` throws ArgumentOutOfRangeException from the ElementEntry constructor if a non-validated header has zero values (low likelihood).
9. System.Net/TextGenerator.cs:30 LookupCharacters contains duplicates ('à' twice, '/' three times, '?' twice), which biases RandomNumberGenerator.GetString toward those characters.

## AsyncPaged

10. AspNetCore.AsyncPaged/Http/AsyncPagedResult.cs:66 calls `_jsonSerializerContext.ResolveJsonTypeInfo<TResult>()` before the try/finally that disposes `_results`. When the context has no metadata for TResult, InvalidOperationException escapes and the sequence (a DB reader, HTTP response or PipeReader) is never disposed, leaking one handle per request. Content-Type is also already set by then. Fix: move the resolution inside the try.
11. System.AsyncPaged/AsyncPagedEnumerable.cs:651 (AsyncPagedFactoryEnumerable.ViewOf) together with AsyncPagedEnumerableFactory.cs Create(factory, strategy): the root enumerable has `_override == null`, so it enumerates the produced sequence with that sequence's own strategy. The `strategy` argument shows only in Enumerator.Strategy (line 752) before the first MoveNextAsync, and then Strategy switches to the inner's value. `AsyncPagedEnumerable.Create(factory, PaginationStrategy.ItemAware)` therefore does not enumerate ItemAware. No test checks a non-default strategy (FactoryTests only asserts NotNull).
12. System.AsyncPaged/System.Text.Json/HttpContentExtensions.cs:88 ReadFromJsonAsAsyncPagedEnumerableCore ignores its `cancellationToken` parameter, so the public cancellationToken argument is dead. The lambda passes `ct`, the token of whichever call first triggers the factory, into ReadAsStreamAsync and DeserializeAsyncPagedEnumerable, and that token is captured by the items iterator. Example: `await seq.GetPaginationAsync(shortTimeoutToken)`, then enumerate later; once shortTimeoutToken cancels, the enumeration throws OperationCanceledException.
13. System.AsyncPaged/Pagination.cs:267,291,304,320 Skip, IsLastPage, HasNextPage and TotalPages run under CheckForOverflowUnderflow=true with no guard. `Pagination.FromSkipTake(0, 20, long.MaxValue)` and the IQueryable derivation both clamp TotalCount to int.MaxValue; TotalPages then computes int.MaxValue + 19 and throws OverflowException. PaginationJsonContext serializes every computed property, so SerializeAsyncPaged and AsyncPagedResult throw for such a pagination. Pagination.Create(100, 30_000_000) also overflows Skip, IsLastPage and HasNextPage.
14. System.AsyncPaged/CursorTokenConverter.cs:51 Format uses `IFormattable.ToString(null, InvariantCulture)`, the general format. DateTime and DateTimeOffset tokens drop fractional seconds (DateTime also drops Kind), and TimeOnly tokens drop seconds ('t' pattern). Keyset pagination over such keys returns duplicated or skipped rows after a round trip. The existing test (CursorTokenConverterTests DateTimeOffset_RoundTrips) uses whole seconds only. A round-trip 'O' format for these types would fix it.
15. System.AsyncPaged/System.Text.Json/JsonDeserializerExtensions.cs:384 PumpAsync catches only JsonException. Any other exception thrown while deserializing (ArgumentOutOfRangeException from Pagination's init setter for a negative PageSize, CurrentPage or TotalCount, or an item type's setter or constructor) propagates without setting `_failure`, without `utf8Json.AdvanceTo` after `ReadAsync`, and without releasing the owned reader. The next consumer then calls ReadAsync on an unadvanced pipe instead of seeing the recorded failure.
16. System.AsyncPaged/OrderedAsyncPagedEnumerable.cs:76 GetAsyncEnumerator always passes Pagination.Empty, even after GetPaginationAsync, unlike every other library sequence, which snapshots the computed pagination. A PageAware or ItemAware strategy set on an ordered sequence (kept through ThenBy by design) therefore works from PageSize 0: PageAware always reports page 1, and ItemAware forces PageSize 1 and loses the source's TotalCount.
17. System.AsyncPaged/QueryPaginationNormalizer.cs:127 (and the Skip arm above it) SkipTakeVisitor overwrites Skip/Take with every constant it meets and visits lambda bodies after the outer chain. For `q.Where(o => o.Lines.AsQueryable().Take(1).Any()).Skip(40).Take(20)` it reports Take=1, giving PageSize 1 and CurrentPage 41. It also removes the subquery's Take(1) from the count query, which changes that predicate's meaning.
18. System.AsyncPaged/AsyncPagedEnumerable.cs:112 AsyncPagedEnumerable<T>.GetAsyncEnumerator does not check `_core.IsDisposed` (GetPaginationAsync does), so enumerating after disposal reads a released source instead of throwing ObjectDisposedException.
19. System.AsyncPaged/AsyncPagedEnumeratorFactory.cs:46 AsyncPagedEnumerator.Create does not null-check `sourceEnumerator`. A null is silently accepted and the enumerator behaves as empty instead of throwing ArgumentNullException.
20. System.AsyncPaged/AsyncPagedEnumerable.cs:215 (design, documented as is) the IQueryable derivation emits `offset:{skip+take}` only when skip > 0, so the first page (`Take(20)` or `Skip(0).Take(20)`) never has a continuation token, and the last page always does. `skip.Value + take.Value` is also checked and throws OverflowException near int.MaxValue.

## System.Handlers

21. Minor, possibly by design. System.Handlers/Mediator.cs:39-44 with System.Handlers/RequestFactory.cs:22. Untyped SendAsync<TResponse>, CreateStreamAsync<TResponse> and CreateStreamPagedAsync<TResponse> cast the resolver's delegate with the call's TResponse. A call through a covariant view (IRequest<object> holding an IRequest<Order> request) finds the resolver, the cast fails, and the call throws 'No handler registered for request type ... returning System.Object'. The message says no handler is registered when one is, just for another response type. I documented the current behaviour in the README and did not change the code.

## System.Data

22. System.Data/DataSqlBuilder.cs:~293 BuildUpdate and ~327 BuildDelete (reached from DataRepository.UpdateAsync and DeleteAsync with a query, and from compiled-query Bind): only query.Predicate is written. Skip, Take, Top, OrderBy, GroupBy, Distinct and Joins are ignored without any error. For example, repository.DeleteAsync(DataQuery.For<Order>().OrderBy(o => o.CreatedAt).Take(10).Build()) emits 'DELETE FROM Orders' and deletes every row. This can lose data: a paged or limited query should either be rejected with NotSupportedException or translated into a limited UPDATE/DELETE. For now the behaviour is documented in the README and the XML docs. Joined predicates do fail, with InvalidOperationException from BuildParameterBindings.
23. System.Data/GlobalSuppressions.cs:17-20 (attribute code, not edited): four suppressions target fields that no longer exist anywhere in the library: ~F:System.Data.DataSqlMapper._ctorDelegateCache, _ctorParamNamesCache, _setterCache and _typeMetadataCache. They should be removed.
24. System.Data/GlobalSuppressions.cs:12-16 (not edited): the five DataSqlBuilderFactory targets (_mySqlBuilder, _postgreSqlBuilder, _sqlServerBuilder, _oracleBuilder, _liteSqlBuilder) exist, but they are private readonly instance fields, not static as the justification says. The suppression is probably unnecessary. Meanwhile the static field DataSqlMapper._readerPlans (DataSqlMapper.cs:40) uses the underscore prefix and has no suppression. The other targets exist: DataLoggingCommandInterceptor.DefaultCategoryName, DataRepository`1._entityTypeName, DataQueryBuilder`1._identitySelector (DataQuery.cs:985) and DataSqlBuilder._columnMappingsCache (DataSqlBuilder.Bindings.cs:45).

## System.Events

25. System.Events/IEventPublisher.cs:~95 (IEventPublisherExtensions.PublishAsync(IEnumerable<IEvent>)): `catch (Exception) when (exception is not InvalidOperationException)` also wraps OperationCanceledException/TaskCanceledException in InvalidOperationException. Why it is a defect: a cancelled multi-event publish cannot be told apart from a real failure; `catch (OperationCanceledException)` does not fire, and hosts treat it as an error instead of a shutdown. Documented as-is in the README.
26. System.Events/Data/IRequiresEventStorage.cs: a public marker interface that no component of any library in the repository reads (a grep found only its declaration). Its doc describes behaviour ('stored after successful processing') that nothing implements. Per the public-NuGet rule I did not delete it; I added a remark that the library does not act on it. The owner should decide whether a behavior should honour it.
27. System.Events/Data/EventStore.cs:~180 DeleteStreamAsync stamps DeletedOn with DateTime.UtcNow, and DataEvent.CreatedOn defaults to DateTime.UtcNow, while SubscribeToAllStreams compares CreatedOn with the injected TimeProvider (cutoff = _clock.GetUtcNow() - CommitLag). Why it is a defect: with a non-system TimeProvider (tests, or a skewed clock) the commit-lag window is computed against a different clock than the one that stamped the rows.
28. System.Events/Data/InboxStore.cs:~320 (InsertAsync): when the first insert loses the race and the re-read winner is already PROCESSED, the receive returns PROCESSING (InboxEventDeferredException, redelivery) instead of DUPLICATE. This is benign (the next receive reports DUPLICATE) but causes an unnecessary redelivery.

## System.Rests

29. System.Rests/IPatchOperation.cs:126 (ctor PatchOperation(string op, string from, string path)) - `new PatchOperation("replace", "/name", "Jane")` (or Add/Test with any string value) binds to the (op, from, path) overload and produces {op:replace, from:"/name", path:"Jane"} with no value. This is a silently wrong JSON Patch from an API the README presents as directly constructible. Patch.* helpers avoid it only because their value parameter is typed object. Documented in the XML docs and README; the overload set should be disambiguated (factory methods or distinct parameter shapes)
30. System.Rests/RestLocationValidation.cs:90 + RequestBuilders/RestComposition.cs:44 - a request implementing both IRestString and IRestPatch passes validation under BodyFormat.String, so both RestPatchComposer and RestStringComposer run (both Order 100). The string composer is registered last: it replaces the patch body via `context.Message.Content = content` without disposing the replaced ByteArrayContent, and the patch operations are silently dropped. Validation should reject the combination, or SetBody should refuse to overwrite an existing body
31. System.Rests/RestClient.cs:249 (catch Exception when not ArgumentNullException/RestConfigurationException) - a missing IJsonSerializerContext surfaces from GetServices<IRestRequestComposer>() (RestRequestFactory) or GetServices<IRestResponseComposer>() (RestResponseFactory) as the DI container's InvalidOperationException. It is turned into a 500 failure result instead of propagating like other misconfigurations (RestConfigurationException), so callers go looking for a server error. Documented in the README
32. System.Rests/RestClient.cs:231-249 - when HttpClient.Timeout (100 s by default) elapses before RestClientOptions.Timeout, the TaskCanceledException is not matched by the timeout catch (timeoutCts not cancelled) and maps to 504 through GetHttpStatusCode, while the documented client timeout is a 408 with a TimeoutException. Two timeouts, two statuses. Documented in the README; consider mapping it to 408 or aligning HttpClient.Timeout with Options.Timeout
33. System.Rests/RestRequestBuilder.cs:231,241,252 (RequiresAuthentication overloads set IsSecured = true) - a builder request that carries its own Authorization header is flagged secured, so a registered RestAuthorizationHandler's ApplySecurityAsync runs for it and, written the usual way, replaces the explicit header. [RestPost]/[RestPut]/[RestDelete]/[RestPatch] with Location.BasicAuth have the same problem because IsSecured defaults to true. Plausibly by design; documented, and the README handler sample now guards against it
34. System.Rests/RequestBuilders/RestHeaderComposer.cs:71 - with a header model name, the combined header is added with TryAddWithoutValidation without removing an existing value of that name, unlike the per-entry path, which replaces. An interceptor-set header of the same name produces two values. Minor inconsistency, documented

## Validations+EF

35. System.Validations/SpecificationExtensions.cs:28-77 - the ISpecification<T> extensions include And, Or, OrElse and Not but no AndAlso. Only Specification<T> has an AndAlso instance method. So Specification.GreaterThan(...).AndAlso(other), on the ISpecification<T> that every factory returns, does not compile, while .OrElse(other) does; callers must use Specification.AndAlso(a, b). The extension set is asymmetric. Documented in the README; not fixed.
36. System.Validations/SpecificationExtensions.cs:110-215 - Any/All/First/FirstOrDefault/Single/SingleOrDefault/Count extend only IEnumerable<T>. dbContext.Users.Count(spec) binds to them and runs the whole query client-side; nothing warns. Only Where has an IQueryable overload. This is a design gap, not a crash. Documented in the README.
37. System.EntityFramework/DependencyInjection/ServiceCollectionExtensions.cs:157 and :199 - two overloads, AddXEntityRepositories(ServiceLifetime, params (Type, Type)[]) and AddXEntityRepositories(ServiceLifetime, params IEnumerable<Assembly>), are both applicable in expanded form when no extra argument is given. `services.AddXEntityRepositories(ServiceLifetime.Scoped)` is therefore most likely ambiguous (CS0121), and the documented 'calling assembly when none is given' path is reachable only with an explicit empty Assembly sequence. Not compiled here; see unverified.
38. System.EntityFramework/EntityUnitOfWork.cs:18 - the constructor null-checks context but not serviceProvider. A null serviceProvider fails later, in GetRepository, with NullReferenceException instead of ArgumentNullException at construction. Minor.

## Generators

39. System.Generators/EventConsumerRegistrationGenerator.cs:155-162 (ConsumedEvent built without an accessibility check): the consumer's own accessibility is checked, but its event type argument is only checked for error-form [Obsolete], not for accessibility. Example: inside public class Outer, a private record Secret : EventBase and an internal class SecretConsumer : IEventConsumer<Secret>. The generator emits AddXEventConsumer<global::Outer.Secret, global::Outer.SecretConsumer>(services, null), which fails with CS0122 instead of XEC001. HandlerSourceGenerator checks request/response accessibility for the same situation, so the two generators are inconsistent. Documented in the README as XEC001 covering the consumer only.
40. System.Generators/OptionalJsonConverterGenerator.Emitter.cs:29, DataValueGenerator.Emitter.cs:32, DataRepositoryRegistrationGenerator.Emitter.cs:30 (and DataRecordGenerator.Emitter.cs:40, which disables only CS0612/CS0618): these generated files do not use Usage.SuppressedIds. A warning-form [Obsolete] T (plain, or with a DiagnosticId) or an [Experimental] T therefore raises CS0618 / its custom id / its experimental id inside the generated file, where the user cannot suppress it. With TreatWarningsAsErrors that breaks the build, and an [Experimental] T is an error by default. The handler, event, validator and service generators handle this case. The README now states the actual behaviour.
41. System.Generators/DataQueryArgsGenerator.Emitter.cs:78-112: the placeholder factory is emitted as new T(...) without accounting for required members. A [DataQueryArgs] type with required members that the chosen constructor does not set ([SetsRequiredMembers]) yields CS9035 in the generated file instead of an XDQ002 diagnostic. The other generators guard this with RequiredMembers.
42. System.Generators/DataQueryArgsGenerator.Emitter.cs:63 and :101: slot names are written raw into ReadSlots() and the object initializer, without Identifiers.Member. A property whose name is a C# keyword (declared as @class) produces invalid code (new object?[] { class }).

## Root docs

43. System.Net/Results/Result.cs:259/263 and :368 Equals is not symmetric between Result and Result<TValue>. Result.Equals(object) casts to Result and compares content, so `Result.Success().Equals((object)Result.Success<string>(null))` is true. Result<TValue>.Equals(object) casts to Result<TValue>, so the reverse call is false. This breaks the Object.Equals symmetry contract and can make HashSet/Dictionary lookups depend on argument order. Documented as-is in RESULT_PATTERN.md 'Equality Comparison Details'.
44. System.Rests/RestResponse.cs:170-176 with RestResponseExtensions.cs:30-50 (plausible leak): ToRestResponse<TResult>() / ToRestResponseValidated<TResult>(throwOnMismatch: false) mark the original as relinquished, but Result.ToResult<TResult>() drops a value that is not a TResult (default(TResult)). When the dropped value is IDisposable (a Stream or HttpContent-backed value), neither response disposes it any more.

## Also noted

45. System.AsyncPaged: the hidden overloads and the PaginationStrategy aliases (None/PerPage/PerItem, WithPerPageStrategy, ...) marked EditorBrowsable(Never) exist for compatibility with versions that were never published; on a first release they can go (owner confirms removals).
46. System.Generators: AnalyzerReleases files: keep them in step with the DiagnosticDescriptors when a rule is added.

## Triage (2026-10-02, six read-only agents)

Verdicts: 41 confirmed; item 8 not reachable through the public API (a guard only); item 1 partly refuted (the
`[DynamicallyAccessedMembers]` annotation is required); item 46 is housekeeping, closed. "Owner" marks a decision with
the recommendation first.

| # | Library | Verdict | Fix (recommended) | Owner |
|---|---|---|---|---|
| 22 | Data | data loss; joins dropped too | reject a query with Skip/Take/Top/OrderBy/GroupBy/Having/Distinct/Joins in BuildUpdate/BuildDelete (NotSupportedException); README shows select-keys-then-update | reject / translate per dialect / typed filter API |
| 23, 24 | Data | dead IDE1006 suppressions | delete GlobalSuppressions.cs | delete / also align .editorconfig / rename to s_ |
| 21 | Handlers | misleading error | RequestFactory names the registered response type | precise error / support covariance / reword |
| 29 | Rests | wrong patch built (2 tests hit it) | keep only PatchOperation(op, path) + initializers | that / factory methods only |
| 30 | Rests | patch silently dropped | Validate rejects more than one body interface | — |
| 31 | Rests | misconfiguration reported as 500 | factories turn the DI failure into RestConfigurationException | that / nullable context / throwing factories |
| 32 | Rests | 504 vs 408 for the two timeouts | both 408 | 408 / infinite HttpClient.Timeout / document |
| 33 | Rests | explicit Authorization overwritten; bare "Bearer" | flag secured only when Authorization is absent or has no parameter | that / builder only / document |
| 34 | Rests | header added twice | remove before add | — |
| 44 | Rests | dropped IDisposable value leaks | move the value's ownership only when it is null or a TResult | that / dispose at conversion / throw on mismatch |
| 10 | AsyncPaged | leak per misconfigured request | resolve type info inside the try | — |
| 11 | AsyncPaged | strategy argument not applied | remove the parameter (WithStrategy) | remove / nullable override / keep |
| 12 | AsyncPaged | token ignored | the parameter is the sequence's lifetime token | wire / remove (ripples into Rests) |
| 13 | AsyncPaged | OverflowException | long arithmetic, Skip saturates | saturate / reject at construction |
| 14 | AsyncPaged | keyset rows duplicated/skipped | "O" round-trip format for DateTime/DateTimeOffset/TimeOnly | — |
| 15 | AsyncPaged | wrong error to the next consumer | record any exception | — |
| 16 | AsyncPaged | ordered sequence starts from Empty | share the computed pagination | — |
| 17 | AsyncPaged | subquery Take read as the page | walk the source chain only | — |
| 18 | AsyncPaged | enumerates a disposed source | ObjectDisposedException | — |
| 19 | AsyncPaged | null accepted | ArgumentNullException | — |
| 20 | AsyncPaged | token on the wrong pages; overflow | token means "a next page exists"; long arithmetic | that / overflow only / drop offset tokens |
| 45 | AsyncPaged | 25 hidden/alias members | remove them (keep the explicit interface bridge) | owner confirms removal |
| 1 | Net | LazyResolved is eager | Lazy<T>(provider.GetRequiredService<T>) | — |
| 2 | Net | keyed/open-generic decorated wrongly | skip keyed; throw for open registrations and open decorator types | keyed: skip / keep key / throw |
| 3 | Net | wrapped service never disposed | re-register the original under a unique key; the container owns it | — |
| 4 | Net | runtime cast failure | serialize as IEnumerable<ElementEntry> | — |
| 5 | Net | results share mutable collections | copy them | — |
| 6 | Net | 404 reads back as 200 | public init on the result properties | init / JsonInclude internal / keep |
| 7 | Net | key stored with the ciphertext; fixed IV; no MAC | AES-256-GCM, random nonce, key not stored; separate password hashing API | GCM + hashing / GCM only / wrap exception only |
| 8 | Net | unreachable | skip empty headers | — |
| 9 | Net | biased generator | remove duplicate characters | — |
| 43 | Net | Equals not symmetric | exact-type equality | exact type / content, symmetric |
| 25 | Events | cancellation wrapped | no wrapping: the handler's exception, as for one event | no wrap / exclude cancellation only |
| 26 | Events | marker read by nothing | remove IRequiresEventStorage | remove / implement / keep |
| 27 | Events | two clocks for the commit lag | stamp CreatedOn/DeletedOn from the injected clock | clock + default / no default / database time |
| 28 | Events | needless redelivery | a lost race reports the winner's settled state | — |
| 35 | Validations | AndAlso missing | add the extension | — |
| 36 | Validations | IQueryable evaluated in memory | IQueryable overloads of the 7 operators | add / remove IEnumerable ones / analyzer |
| 37 | EntityFramework | CS0121 | require the first assembly; drop GetCallingAssembly | require / rename / remove the scan |
| 38 | EntityFramework | late NullReferenceException | null-check | — |
| 39 | Generators | CS0122 in generated code | accessibility check on the event type → XEC001 | — |
| 40 | Generators | obsolete/experimental types break generated code | Usage.SuppressedIds in 4 generators; error-form [Obsolete] skipped with the existing diagnostic | new repository diagnostic: no / yes |
| 41 | Generators | CS9035 in generated code | set required members in the placeholder | set them / XDQ002 |
| 42 | Generators | keyword names break generated code | escape every emitted name | — |

Batches (one branch each, TDD, final review): 1 Data + Handlers, 2 Rests, 3 AsyncPaged, 4 System.Net, 5 Events,
6 Validations + EntityFramework + Generators.

Owner decisions (2026-10-02): every recommendation in the table accepted; item 7 = AES-256-GCM + a separate password
hashing API; removals of item 45 (AsyncPaged aliases, keeping the explicit interface bridge) and item 26
(IRequiresEventStorage) confirmed; item 22 = reject.

Batch 1 (Data + Handlers, branch fix/defects-data-handlers): items 21-24 fixed. Final review: 1 Important (a custom
resolver returning a delegate of another shape crashed in the covariance check) and 6 Minor, all fixed; on the
reviewer's note the repository also refuses a limited query before reaching a custom IDataSqlBuilder.

Batch 2 (Rests, branch fix/defects-rests): items 29-34 and 44 fixed. Final review: 3 Important (the configuration
wrapper misreported a disposed provider and unrelated construction failures with the JSON context hint; the widened
timeout catch named the wrong duration for a ConnectTimeout; the model-header Remove could throw for a content-scoped
name) and 5 Minor (README ownership, response interceptors resolved after composing, per-send allocations, JSON
round-trip test, doc gaps), all fixed.

Batch 3 (AsyncPaged, branch fix/defects-asyncpaged): items 10-20 and 45 fixed (the hidden comparer-less and
ValueTask<bool> forwarders, the strategy alias methods and the None/PerPage/PerItem enum names removed; the explicit
IAsyncEnumerable<T>.GetAsyncEnumerator bridge stays). Final review: 2 Important (the README still described Create(factory)'s
strategy argument; skip = int.MaxValue with take = 1 overflowed the page number) and 9 Minor (a negative Skip gave a
wrong offset token, the normalizer read a page below a Where or under another page, NextPage overflow, DateTimeOffset
cursor styles, doc gaps, binding pins and test gaps), all fixed.

Batch 4 (System.Net, branch fix/defects-net): items 1-9 and 43 fixed. LazyResolved keeps the trimming annotation
(Lazy<T> requires it). Item 8 cannot be reached through HttpHeaders (an empty header is not stored); the guard stays.
TextCryptography: AES-256-GCM with a random nonce and salt, the passphrase not stored, Decrypt(value, key) throws
CryptographicException for any value that does not decrypt; HashPassword/VerifyPassword (PBKDF2-HMAC-SHA256, the
iteration count stored in the hash, constant-time comparison); AreEqual removed. Final review: 3 Important (== and Equals disagreed
on Result<TValue>; encryption shared the password iteration count with no format version; ARCHITECTURE.md stale) and
13 Minor (decorator checks at decoration time, a closed type served by an open registration, strict UTF-8, early
platform check, hash format bounds, docs, tests, BOMs), all fixed.

Batch 5 (Events, branch fix/defects-events): items 25-28 fixed. The batch publish propagates the failure as it is;
IRequiresEventStorage removed; the stores stamp CreatedOn/DeletedOn with the injected clock (DataEvent keeps its
DateTime.UtcNow default); a lost inbox race reports the winner's settled state. The unused internal
GetServiceDescriptors copy in IEventExtensions removed. Final review: 1 Important (a stored time read back without a kind
took the host's offset: OccurredOn and RetryAfter are UTC now on every provider) and 9 Minor (one inbox mapping for
the receive and the lost race, the batch publish checks the token, clock docs, tests), all fixed.

Batch 6 (Validations + EntityFramework + Generators, branch fix/defects-validations-ef-generators): items 35-42
fixed. AndAlso on ISpecification<T>; IQueryable<T> overloads of Any/All/First/FirstOrDefault/Single/SingleOrDefault/
Count; AddXEntityRepositories requires a first registration or assembly (no calling-assembly default); the unit of
work null-checks its provider; XEC001 for an inaccessible event type; the data value, repository, record and
Optional<T> generators disable the ids their types raise and skip an error-form [Obsolete] type (XDV003, XDR003,
XOJ001; a repository silently); the args placeholder sets required members; keyword names are escaped. Final review: 1 Important (the primitive behind a value column
raised its [Experimental]/[Obsolete] id in the record file) and 7 Minor (error-form [Obsolete] members, type and
namespace keywords, an inaccessible repository interface, paramName, XEC001 and XDR003 wording, tests), all fixed;
the review's tests also exposed a hint name with '@' for a keyword type (the generator failed) and an ambiguous
placeholder for a record with one reference-type parameter, both fixed.
