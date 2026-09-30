# System.Rests R1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.Rests builds on the 10.1.0 libraries, flows Xpandables.Generators, and has no reflection: request metadata and stream deserializers are generated into an automatic registry.

**Architecture:** A new `RestRequestGenerator` emits, per `IRestRequest` type, a `RestRequestMetadata` (its `[Rest…]` attribute rebuilt as code, its closed stream / paged-stream deserializer factory) registered by a module initializer into `RestRequests`, which probes a request type's module on first lookup (the `DataRecords` pattern). `RestAttributeProvider` and the deserializer factories read the registry; the assembly-scanning registrations and the resolver machinery are removed.

**Tech Stack:** .NET 10, C#, Roslyn incremental generators, xUnit, Microsoft.Extensions.Http, Docker SDK container.

**Spec:** `docs/superpowers/specs/2026-09-30-system-rests-r1-design.md`

## Global Constraints

- Native AOT by source generation; no reflection fallback; no `[Obsolete]`; no `UnconditionalSuppressMessage`.
- Breaking changes are free (10.1.0 unreleased) and documented (BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md).
- Tests run in the .NET SDK container; the build stays at 0 warnings.
- Every final-review finding is fixed, minors included (owner rule).
- Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; never push.

## Review Focus

1. A request whose `[Rest…]` attribute is on a base class declared in another assembly — the generated metadata must carry it (pinned in Task 4 by `AttributeOnABaseInAReferencedAssembly_IsRebuilt`).
2. A generic request type (`GetPage<T> : IRestRequestStream<T>`) — its closed instances must still find their attribute (pinned in Task 3 by `GenericRequest_FindsTheAttributeOfItsDefinition`).
3. A request implementing both `IRestAttributeBuilder` and `IRestRequestStream<T>` — no attribute emitted, the deserializer still generated (pinned in Task 4 by `BuilderStreamRequest_GetsItsDeserializerOnly`).
4. A stream request sent without any registration call — the response composes (pinned in Task 5 by `StreamRequest_ComposesThroughTheGeneratedFactory`).
5. The caller cancelling while the response body streams — cancellation surfaces, it is not turned into a failed response (pinned in Task 2 by `CallerCancellation_Rethrows`).

---

### Task 0: Workspace

- [ ] **Step 1**

```bash
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=.superpowers/sdd/2026-09-30-system-rests-r1; mkdir -p $W
sed -e "s#2026-09-30-system-data-d4-finalisation#2026-09-30-system-rests-r1#" \
    -e 's#System.Data.Tests/System.Data.Tests.csproj System.Events.Tests/System.Events.Tests.csproj#System.Rests.Tests/System.Rests.Tests.csproj#' \
    -e 's#System.Data/System.Data.csproj System.Events/System.Events.csproj#System.Rests/System.Rests.csproj#' \
    .superpowers/sdd/2026-09-30-system-data-d4-finalisation/green.sh > $W/green.sh
printf '# SDD ledger — plan: docs/superpowers/plans/2026-09-30-system-rests-r1.md\n' > $W/progress.md
grep -n "TESTS=\|LIBS=" $W/green.sh
```

Expected: `green.sh` builds Generators + Rests and runs Generators.Tests + Rests.Tests.

---

### Task 1: Build on 10.1.0

**Files:** `System.Rests/RequestBuilders/RestRequestDefinitionTypes.cs:103`, `System.Rests/RestSettings.cs:225`,
`System.Rests/System.Rests.csproj`, `System.Rests.Tests/System.Rests.Tests.csproj`

- [ ] **Step 1: RED** — `bash $W/green.sh` → Expected: `error CS0117: 'ElementCollection' does not contain a definition for 'Empty'`.
- [ ] **Step 2: Fix**
  - `_resolvedHeaders ?? _state.Headers ?? ElementCollection.Empty` → `_resolvedHeaders ?? _state.Headers ?? []`.
  - `RestSettings.cs:225` remark: `System.MimeTypes` → `System.Net.Mime.MediaTypeNames`.
  - csproj: `Version`/`PackageVersion` `10.1.0`, `AssemblyVersion`/`FileVersion` `10.1.0.0`; add
    `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />` (as System.Events.csproj:87).
  - System.Rests.Tests.csproj: add `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />` (as System.Events.Tests.csproj:28).
- [ ] **Step 3: GREEN** — `bash $W/green.sh` → Expected: 0 warnings; Rests.Tests pass (record the count — the first run on master). Any failure is a pre-existing defect: fix test-first and ledger it.
- [ ] **Step 4: Commit** — "System.Rests builds on 10.1.0 and flows the generators (R1)".

---

### Task 2: Caller cancellation rethrows

**Files:** `System.Rests/RestClient.cs:196-225`; Test: `System.Rests.Tests/RestClientBehaviourTests.cs` (new)

- [ ] **Step 1: Test harness and failing tests**

```csharp
using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace System.Rests.Tests;

/// <summary>RestClient against a stub handler (System.Rests R1).</summary>
public sealed class RestClientBehaviourTests
{
	[Fact] // Review Focus 5
	public async Task CallerCancellation_Rethrows()
	{
		using var cancel = new CancellationTokenSource();
		IRestClient client = Client(new StubHandler(async (_, token) =>
		{
			await cancel.CancelAsync();
			token.ThrowIfCancellationRequested();
			return new HttpResponseMessage(HttpStatusCode.OK);
		}));

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync(new PingRequest(), cancel.Token));
	}

	[Fact]
	public async Task Timeout_IsA408Response()
	{
		IRestClient client = Client(new StubHandler(async (_, token) =>
		{
			await Task.Delay(Timeout.Infinite, token);
			return new HttpResponseMessage(HttpStatusCode.OK);
		}), timeout: TimeSpan.FromMilliseconds(50));

		RestResponse response = await client.SendAsync(new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
	}

	[Fact]
	public async Task IOException_IsA500Response()
	{
		IRestClient client = Client(new StubHandler((_, _) => throw new IOException("broken pipe")));

		RestResponse response = await client.SendAsync(new PingRequest());

		Assert.Equal(HttpStatusCode.InternalServerError, response.Result.StatusCode);
	}

	internal static IRestClient Client(HttpMessageHandler handler, TimeSpan? timeout = null)
	{
		var services = new ServiceCollection();
		services.AddXRestAttributeProvider().AddXRestRequestFactory().AddXRestResponseFactory()
			.AddXRestRequestComposers().AddXRestResponseComposers();
		services.AddSingleton<IJsonSerializerContext>(new DefaultJsonSerializerContext(new System.Text.Json.JsonSerializerOptions { TypeInfoResolver = RestTestsJsonContext.Default }));
		if (timeout is { } value)
		{
			services.Configure<RestClientOptions>(options => options.Timeout = value);
		}

		services.AddXRestClient<RestClient>((_, http) => http.BaseAddress = new Uri("http://stub/")).ConfigurePrimaryHttpMessageHandler(() => handler);
		return services.BuildServiceProvider().GetRequiredService<IRestClient>();
	}

	internal sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
	}
}

[RestGet("/ping")]
public sealed class PingRequest : IRestRequest;
```

Match: `SendAsync` name/signature of `IRestClient`; the DI method names (`AddXRestAttributeProvider`…); the
`IJsonSerializerContext` registration the Rests tests already use (reuse their JSON context type instead of
`RestTestsJsonContext` if one exists; else add `[JsonSerializable(typeof(...))] internal partial class RestTestsJsonContext : JsonSerializerContext`);
`RestClientOptions.Timeout`; `ConfigurePrimaryHttpMessageHandler` (Microsoft.Extensions.Http). Resilience handlers
registered by `AddXRestClient` may retry — if they do, disable them for the harness and ledger it.

- [ ] **Step 2: RED** — `bash $W/green.sh "FullyQualifiedName~RestClientBehaviourTests"` → Expected: `CallerCancellation_Rethrows` FAILS (a failed response is returned); the other two pass or reveal defects (ledger).
- [ ] **Step 3: Fix** — in `RestClient.SendAsync`, after the timeout `catch` and before the general one:

```csharp
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			// The caller cancelled: that is theirs to handle, not a failed response.
			throw;
		}
```

- [ ] **Step 4: GREEN** — all Rests tests pass.
- [ ] **Step 5: Commit** — "RestClient rethrows the caller's cancellation (R1)".

---

### Task 3: The `RestRequests` registry

**Files:** Create `System.Rests/RestRequests.cs`; modify `System.Rests/RestAttributeProvider.cs`, `System.Rests/RestStreamDeserializerResolution.cs` (factories);
Test: `System.Rests.Tests/RestRequestsTests.cs` (new)

**Interfaces — Produces:**

```csharp
public sealed class RestRequestMetadata(
	Type requestType,
	Func<RestAttribute>? attribute,
	Type? streamResultType = null,
	Func<IServiceProvider, IRestStreamDeserializer>? streamDeserializer = null,
	Type? pagedResultType = null,
	Func<IServiceProvider, IRestStreamPagedDeserializer>? pagedDeserializer = null);

public static class RestRequests
{
	public static void Register(RestRequestMetadata metadata);
	public static bool TryGet(Type requestType, [NotNullWhen(true)] out RestRequestMetadata? metadata);
	internal static IRestStreamDeserializer? CreateStreamDeserializer(Type resultType, IServiceProvider serviceProvider);
	internal static IRestStreamPagedDeserializer? CreatePagedDeserializer(Type resultType, IServiceProvider serviceProvider);
}
```

- [ ] **Step 1: Failing tests** (hand-registered metadata; types private to the test so the generator of Task 4 never sees them — make them `file`-scoped or nested private)

```csharp
public sealed class RestRequestsTests
{
	[Fact]
	public void RegisteredRequest_ItsAttributeIsBuiltEachTime()
	{
		RestRequests.Register(new RestRequestMetadata(typeof(HandRegistered), static () => new RestGetAttribute("/hand")));

		Assert.True(RestRequests.TryGet(typeof(HandRegistered), out RestRequestMetadata? metadata));
		RestAttribute first = metadata.Attribute!();
		Assert.Equal("/hand", first.Path);
		Assert.NotSame(first, metadata.Attribute!());
	}

	[Fact] // Review Focus 2
	public void GenericRequest_FindsTheAttributeOfItsDefinition()
	{
		RestRequests.Register(new RestRequestMetadata(typeof(HandGeneric<>), static () => new RestGetAttribute("/generic")));

		Assert.True(RestRequests.TryGet(typeof(HandGeneric<int>), out RestRequestMetadata? metadata));
		Assert.Equal("/generic", metadata.Attribute!().Path);
	}

	[Fact]
	public void StreamDeserializer_ByResultType_PrefersTheOneInDI()
	{
		RestRequests.Register(new RestRequestMetadata(typeof(HandStream), null, typeof(HandItem),
			static sp => sp.GetService(typeof(IRestStreamDeserializer<HandItem>)) as IRestStreamDeserializer ?? new DefaultRestStreamDeserializer<HandItem>()));
		var custom = new CustomDeserializer();
		var services = new ServiceCollection().AddSingleton<IRestStreamDeserializer<HandItem>>(custom).BuildServiceProvider();

		Assert.Same(custom, RestRequests.CreateStreamDeserializer(typeof(HandItem), services));
		Assert.IsType<DefaultRestStreamDeserializer<HandItem>>(RestRequests.CreateStreamDeserializer(typeof(HandItem), new ServiceCollection().BuildServiceProvider()));
	}
	// HandRegistered : IRestRequest; HandGeneric<T> : IRestRequest; HandStream : IRestRequestStream<HandItem>;
	// HandItem record; CustomDeserializer : IRestStreamDeserializer<HandItem> — nested private types.
}
```

(`CreateStreamDeserializer` is internal: the tests reach it only if Xpandables.Rests grants `InternalsVisibleTo` to
its tests; check `GlobalSuppressions.cs`/csproj. If not, assert through `RestStreamDeserializerFactory.CreateDeserializer(Type)` instead.)

- [ ] **Step 2: RED** — compile error (types missing).
- [ ] **Step 3: Implement** `RestRequests` like `DataRecords`: two `ConcurrentDictionary`s (by request type; by result type for stream and paged factories, filled on `Register` with `TryAdd`); `TryGet` looks up the type, then its generic definition (`requestType.IsConstructedGenericType ? requestType.GetGenericTypeDefinition()`), then runs `RuntimeHelpers.RunModuleConstructor(requestType.Module.ModuleHandle)` once and looks again. `RestAttributeProvider.GetRestAttribute`: first `RestRequests.TryGet(request.GetType(), out var metadata)` (the probe also registers the stream factories before the response is composed), then `IRestAttributeBuilder`, then `metadata?.Attribute?.Invoke()`, else today's `InvalidOperationException` (same message). `RestStreamDeserializerFactory(IServiceProvider)`: `CreateDeserializer(Type type) => RestRequests.CreateStreamDeserializer(type, serviceProvider)`; paged alike; the generic overloads unchanged.
- [ ] **Step 4: GREEN** — note the existing `RestAttributeProviderTests` now fail (no generator yet): expected until Task 4; run only the new tests here.
- [ ] **Step 5: Commit** — "RestRequests registry: attribute and stream factories by request type (R1)".

---

### Task 4: `RestRequestGenerator`

**Files:** Create `System.Generators/RestRequestGenerator.cs` (+ `.Parser.cs`, `.Emitter.cs` if it grows past ~300 lines);
Test: `System.Generators.Tests/RestRequestGeneratorTests.cs`

- [ ] **Step 1: Failing generator tests** (the `DataRecordGeneratorTests` harness: `Run(source)`, `Compile`, `Image`, `References()` — add `typeof(System.Rests.IRestRequest).Assembly.Location` to the references; System.Generators.Tests must reference System.Rests for that)

```csharp
[Theory]
[InlineData("RestGet", "RestGetAttribute")]
[InlineData("RestPost", "RestPostAttribute")]
[InlineData("RestPut", "RestPutAttribute")]
[InlineData("RestDelete", "RestDeleteAttribute")]
[InlineData("RestPatch", "RestPatchAttribute")]
[InlineData("RestHead", "RestHeadAttribute")]
[InlineData("RestOptions", "RestOptionsAttribute")]
[InlineData("RestTrace", "RestTraceAttribute")]
[InlineData("RestConnect", "RestConnectAttribute")]
public void MethodAttribute_IsRebuilt(string attribute, string type)
{
	GeneratorRun run = Run($$"""
		using System.Rests;
		namespace App;
		[{{attribute}}("/items/{id}", IsSecured = true, Location = Location.Query | Location.Path, Scheme = "Basic")]
		public sealed class Item : IRestRequest;
		""");

	Assert.Empty(run.Errors);
	string output = run.Source("RestRequests.Registrations.g.cs");
	Assert.Contains($"new global::System.Rests.{{type}}(\"/items/{id}\")", output);
	Assert.Contains("IsSecured = true", output);
	Assert.Contains("Scheme = \"Basic\"", output);
	Assert.Contains("Location = (global::System.Rests.Location)", output);
}

[Fact] public void InheritedAttribute_IsRebuilt() { /* [RestGet("/base")] abstract class Base : IRestRequest; class Derived : Base; → Derived registered with /base; Base (abstract) not */ }
[Fact] public void AttributeOnABaseInAReferencedAssembly_IsRebuilt() { /* library compiled with Image(...), app derives */ }
[Fact] public void BuilderRequest_GetsNoAttribute() { /* : IRestRequest, IRestAttributeBuilder → registered with attribute null */ }
[Fact] public void BuilderStreamRequest_GetsItsDeserializerOnly() { /* : IRestRequestStream<Row>, IRestAttributeBuilder → attribute null, stream factory present */ }
[Fact] public void StreamAndPaged_GetClosedFactories() { /* IRestRequestStream<Row> → "DefaultRestStreamDeserializer<global::App.Row>"; IRestRequestStreamPaged<Row> → "DefaultRestStreamPagedDeserializer<global::App.Row>" */ }
[Fact] public void GenericRequest_RegistersItsDefinition() { /* class Page<T> : IRestRequest with [RestGet] → typeof(global::App.Page<>) */ }
[Fact] public void GenericStreamRequest_Xrr003() { /* class Page<T> : IRestRequestStream<T> → XRR003 warning, attribute still registered */ }
[Fact] public void InaccessibleRequest_Xrr002() { /* private nested request → XRR002 */ }
[Fact] public void InaccessibleAttribute_Xrr001() { /* private nested attribute deriving RestAttribute → XRR001 */ }
[Fact] public void NoRestsReference_GeneratesNothing() { /* compilation without System.Rests → no source */ }
```

Write each body in full in the style of the first test (the comment gives the source and the assertion).

- [ ] **Step 2: RED** — compile error (generator missing).
- [ ] **Step 3: Implement** the generator on the `EventConsumerRegistrationGenerator` pattern:
  - candidates: class / record-class declarations with a base list; symbol non-abstract, non-static, implementing
    `System.Rests.IRestRequest` (metadata name); skip when the compilation *is* Xpandables.Rests or lacks it;
    partial types parsed once;
  - attribute: the first attribute whose class derives from `System.Rests.RestAttribute`, on the type then each base;
    emit `static () => new {AttributeClass}({ctor args}) { Name = value, … }` with `TypedConstant` → C# literal
    (string escaped, bool, numeric, enum as `(global::Enum)value`, `null`, `typeof(...)`, arrays); inaccessible
    attribute class → XRR001 (Warning), no attribute;
  - `IRestAttributeBuilder` implemented → attribute `null`;
  - streams: the `T` of `IRestRequestStream<T>` / `IRestRequestStreamPaged<T>` →
    `streamResultType: typeof(T), streamDeserializer: static sp => (sp.GetService(typeof(global::System.Rests.IRestStreamDeserializer<T>)) as global::System.Rests.IRestStreamDeserializer) ?? new global::System.Rests.DefaultRestStreamDeserializer<T>()` (paged alike);
  - generic request type: register `typeof(Name<>)` (unbound, `,` per arity) with its attribute; if it is a stream
    request, XRR003 (Warning: "the deserializer of a generic stream request is not generated; implement
    IRestStreamDeserializer<T> on it") and no factory;
  - inaccessible request type → XRR002 (Warning), not registered;
  - output `RestRequests.Registrations.g.cs`: `internal static class {Assembly}RestRequestRegistrations` with a
    `[ModuleInitializer] internal static void Register()` calling `global::System.Rests.RestRequests.Register(new global::System.Rests.RestRequestMetadata(typeof(...), ...));` per request, sorted by name.
- [ ] **Step 4: GREEN** — `bash $W/green.sh` → Expected: generator tests pass; `RestAttributeProviderTests` pass again (their requests are now generated); 0 warnings.
- [ ] **Step 5: Commit** — "RestRequestGenerator: attribute and stream metadata by generation (R1)".

---

### Task 5: Remove the scanning and the resolvers; compose without a call; guard

**Files:** `System.Rests/DependencyInjection/IRestsExtensions.cs:40-105,580-588`, `System.Rests/IRestStreamDeserializerResolution.cs`,
`System.Rests/RestStreamDeserializerResolution.cs`, `System.Rests/ResponseBuilders/RestResponseStream*Composer.cs` (messages, remarks), `System.Rests/RestAttributeProvider.cs` (no `using System.Reflection`);
Test: `System.Rests.Tests/RestClientBehaviourTests.cs`, `System.Rests.Tests/NoReflectionTests.cs` (new)

- [ ] **Step 1: Failing tests**

```csharp
[Fact] // Review Focus 4
public async Task StreamRequest_ComposesThroughTheGeneratedFactory()
{
	IRestClient client = Client(new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
	{
		Content = new StringContent("[{\"Id\":1},{\"Id\":2}]", System.Text.Encoding.UTF8, "application/json"),
	})));

	RestResponse response = await client.SendAsync(new RowsRequest());
	var rows = Assert.IsAssignableFrom<IAsyncEnumerable<Row?>>(response.Result.Value);

	Assert.Equal([1, 2], (await rows.ToListAsync()).Select(row => row!.Id));
}

[RestGet("/rows")]
public sealed class RowsRequest : IRestRequestStream<Row>;

public sealed record Row(int Id);
```

(`Row` must be in the tests' JSON context.) Plus a DI-override test (register `IRestStreamDeserializer<Row>` returning
a fixed sequence → the response enumerates it) and `NoReflectionTests` over `System.Rests` sources for
`GetCustomAttribute`, `MakeGenericType`, `GetTypes()`, `GetInterfaces()`, `Assembly.GetCallingAssembly`, `[Obsolete` (the System.Data guard's code, with the Rests path).

- [ ] **Step 2: RED** — the stream test fails (no provider registered without `AddXRestStreamDeserializers`); the guard fails on the scanning code.
- [ ] **Step 3: Implement** — delete both `AddXRestStreamDeserializers` overloads, `IRestStreamDeserializerResolver(<T>)`,
  `IRestStreamPagedDeserializerResolver(<T>)`, `RestStreamDeserializerResolver<T>`, `RestStreamPagedDeserializerResolver<T>`
  and the open-generic `TryAddTransient` registrations; `AddXRestResponseComposers` also `TryAddSingleton`s the two
  factories and the two providers; the composers' remarks and error messages name the generated metadata
  (implement `IRestStreamDeserializer<T>` on the request, or register `IRestStreamDeserializer<T>` in DI) instead of
  `AddXRestStreamDeserializers`.
- [ ] **Step 4: GREEN** — `bash $W/green.sh` → all pass, 0 warnings. Check the other repository projects that call the removed members: `grep -rn "AddXRestStreamDeserializers\|StreamDeserializerResolver" --include=*.cs . | grep -v "/obj/\|/bin/"` — each hit outside System.Rests goes to a pending-adjustments row.
- [ ] **Step 5: Commit** — "No reflection in Xpandables.Rests: scanning and resolvers removed; composers need no call (R1)".

---

### Task 6: AOT publish check

- [ ] **Step 1** — `$W/flow-probe`: a console app (`PublishAot=true`, `TrimmerSingleWarn=false`, `InvariantGlobalization=true`) referencing the packed Xpandables.Rests (local feed, as the D4 `flow.sh`) that registers the Rests services with a stub `HttpMessageHandler`, sends a `[RestGet]` request with a JSON result and a stream request, prints the values, returns 0 when they match. `$W/flow.sh` packs System.AsyncPaged, System.Generators, System.Net, System.Rests, then publishes and runs it.
- [ ] **Step 2** — `bash $W/flow.sh` → Expected: `publish rc=0`, no `IL2xxx/IL3xxx`, `run rc=0`. A warning from Xpandables.Rests is a finding: fix it test-first in the owning code and ledger it.

---

### Task 7: Docs and closing

- [ ] BREAKING-CHANGES `### Generated request metadata; caller cancellation (Xpandables.Rests)`: `AddXRestStreamDeserializers` removed (nothing to call); resolver interfaces/classes removed; `RestRequests`/`RestRequestMetadata` added; caller cancellation rethrows; status mapping (`IOException` 500, `HttpRequestException` its code); version 10.1.0.
- [ ] MIGRATION: delete `AddXRestStreamDeserializers(...)` calls; a generic stream request implements `IRestStreamDeserializer<T>` (XRR003); catch `OperationCanceledException` for caller cancellation.
- [ ] CHANGELOG `### Xpandables.Rests — R1`; README (the registration section, stream deserializers, cancellation).
- [ ] pending-adjustments: remove the three System.Rests rows; backlog `docs/superpowers/backlog/2026-09-30-system-rests-r2.md` (read-only review passes over correctness, performance, duplication — e.g. the factory/provider layering).
- [ ] `bash $W/green.sh` green; commit "Document System.Rests R1".

---

### Task 8: Final review

- [ ] One read-only Opus reviewer over `git diff bb74a62b..HEAD` with spec, this Review Focus and the ledger rulings; every finding fixed test-first (minors included); ledger; memory; finishing menu.

---

## Amendment tasks (spec amendment A–C, owner 2026-09-30)

### Task 9: Port the archived Rests fixes

- Bring `61996b58` then `d85b246c` (tag `archive/10.1.0-wip`) onto the branch with `git cherry-pick -n`, resolving
  conflicts toward the current code (R1's cancellation, registry-free design of Task 10 wins where they overlap);
  their tests (`RestClientCorrectnessTests` and the adjusted ones) are the RED/GREEN evidence: run them first against
  the current code (copied from the archive commit) to record which fail, then apply the implementation.
- Green: Generators, Rests; ledger each behaviour ported. Commit per archived commit.

### Task 10: Partial implementation instead of the registry

- Generator: per request needing generation, emit `partial` declarations (containing types too) implementing
  `IRestAttributeBuilder` (unless implemented by hand) and adding `IRestStreamDeserializer<T>` /
  `IRestStreamPagedDeserializer<T>` (unless implemented by hand); XRR001, XRR002 (file-local), XRR004 kept; XRR003 removed.
- Analyzer XRR005 (Error): a request needing generation that is not partial (or nested in a non-partial type); code fix
  "Make partial". Generator emits nothing for it.
- Runtime: remove `RestRequests`, `RestRequestMetadata`, the factory/provider interfaces and classes and their
  registrations; `RestAttributeProvider` = `IRestAttributeBuilder` or a clear error (XRR005, partial); composers use
  the request's own deserializer only.
- Tests: generator tests rewritten for partial output (attribute, inherited, cross-assembly base, builder by hand,
  streams incl. generic, nested, file-local, literals, several attributes, caching); analyzer + code fix tests; runtime
  tests updated (registry tests removed, test requests made partial).
- Green + AOT probe (requests partial) + docs (README, BREAKING, MIGRATION, CHANGELOG, R2 backlog).

### Task 11: Final review of the amended branch

- One read-only Opus review over the whole branch; every finding fixed test-first; merge menu.
