# System.Net (Xpandables.Net) re-review — generators and AOT by generation — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's standing choice: inline execution by
> the plan author, one final whole-branch review on the most capable model). Steps use checkbox (`- [ ]`) syntax.

**Goal:** Xpandables.Net references and flows Xpandables.Generators, builds `Optional<T>` JSON converters from generated
registrations instead of reflection, and requires a JSON type-info resolver so JIT and Native AOT behave the same.

**Architecture:** Branch `review/system-net-generators`. Runtime registry first (Task 1), then the generator that fills
it (Task 2), then the package flow and the AOT consumer check (Task 3), the JSON resolver requirement (Task 4), cleanups
(Task 5), docs (Task 6), final verification and review (Task 7).

**Tech Stack:** .NET 10 / C# latest, Roslyn incremental generators (netstandard2.0), System.Text.Json source
generation, xUnit 2.9.3; tests and packing run in the `mcr.microsoft.com/dotnet/sdk:10.0` container.

**Spec:** `docs/superpowers/specs/2026-09-29-system-net-generators-rereview-design.md` (binding; decisions N1–N3).

## Global Constraints

- Version stays `10.1.0`; public API changes go to BREAKING-CHANGES `## 10.1.0`, MIGRATION ("Migrating to
  Xpandables.Net 10.1.0") and CHANGELOG (`### Xpandables.Net — generators re-review`).
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`.
- Nothing added to System.Net carries `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]` or a trimming suppression;
  the IL3050 suppression in `OptionalJsonConverterFactory` is deleted.
- Generators: gated, Parser/Model/Emitter files, value-equatable models (`EquatableArray`, `DiagnosticInfo`,
  `LocationInfo` from `System.Generators/Shared`), a tracking name per step; `Identifiers.Safe` for generated class names.
- `Optional<T>` is `System.Optionals.Optional<T>` (spec wrote `System.Optional`1`; the type's real namespace is
  `System.Optionals`): the generator keys on `System.Optionals.Optional`1`; `OptionalJsonConverters` is declared in
  namespace `System.Optionals`.
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF (normalize new files with the workspace `crlf.py`), Apache header
  on shipped files; commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Green after every commit: `green.sh` (System.Generators and System.Net build with 0 warnings; System.Generators.Tests
  and System.Net.Tests pass).

## Review Focus

1. **`Optional<T>` shapes the generator must name correctly** — `Optional<List<Foo>>`, `Optional<Foo?>` (nullable
   struct), `Optional<Outer.Inner>`, `Optional<string>` — the emitted `Register<…>()` compiles. Tested by Task 2
   `ComplexTypeArguments_Compile`.
2. **Open generic use** — `Optional<T>` inside a generic method or type (`T` a type parameter) emits nothing and no
   diagnostic. Tested by Task 2 `OpenGeneric_Skipped`.
3. **The same `T` registered by two assemblies** keeps the first converter and does not throw. Tested by Task 1
   `Register_Twice_KeepsTheFirst`.
4. **A `T` whose registration lives in its own assembly's module initializer that has not run yet** is found through
   the module probe. Tested by Task 1 `Miss_RunsTheValueTypesModuleInitializer` (the test assembly's own generated
   registration for a type declared in the test assembly, reached through `CreateConverter` before any other use).
5. **`JsonSerializerOptions` with converters but no resolver** make `DefaultJsonSerializerContext` throw at construction,
   and options with a resolver chain do not. Tested by Task 4.

---

### Task 0: Workspace

- [ ] Run `sdd-workspace` for this plan. The ledger's first line is `# SDD ledger — plan: docs/superpowers/plans/2026-09-29-system-net-generators-rereview.md`.
- [ ] Copy `green.sh`, `crlf.py` and `flow.sh` from `.superpowers/sdd/2026-09-29-system-data-d3c-values-and-generated-columns/`.
  - In `green.sh`, set `W=` to the new workspace, `LIBS` to `System.Generators/System.Generators.csproj System.Net/System.Net.csproj`, and `TESTS` to `System.Generators.Tests/System.Generators.Tests.csproj System.Net.Tests/System.Net.Tests.csproj`.
  - Rewrite `flow.sh` for System.Net as in Task 3. Its probe directories are created in Task 3.
- [ ] Run `green.sh` and record the baseline counts in the ledger. No commit.

### Task 1: `OptionalJsonConverters` registry; no reflection in the factory

**Files:** create `System.Net/Optionals/OptionalJsonConverters.cs`; modify `System.Net/Optionals/OptionalJsonConverterFactory.cs`;
test `System.Net.Tests/OptionalJsonConvertersTests.cs` (new).

**Produces:**

```csharp
namespace System.Optionals;

public static class OptionalJsonConverters
{
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static void Register<T>();                       // first registration of a T wins
	internal static JsonConverter? TryCreate(Type valueType); // registry, then one module probe of valueType's module
}
```

- [ ] **RED tests** (`OptionalJsonConvertersTests`). The test types are declared in the test file; none of them may be
  named as `Optional<…>` anywhere in source except where a test says so. Task 2's generator will see such syntax later.
  - `UnregisteredType_Throws`: `new OptionalJsonConverterFactory().CreateConverter(typeof(Optional<>).MakeGenericType(typeof(Unregistered)), new JsonSerializerOptions())`
    throws `NotSupportedException`, and the message contains `Optional<` and `reference Xpandables.Net in the project`.
    Today it builds a converter by reflection, so this fails.
  - `Registered_ReturnsTheConverter`: `OptionalJsonConverters.Register<Registered>()`, then `CreateConverter` returns an
    `OptionalJsonConverter<Registered>`.
  - `Register_Twice_KeepsTheFirst`: two `Register<Twice>()` calls, no exception, and `CreateConverter` works.
  - `BuiltIns_NeedNoRegistration`: `int`, `Guid` and `DateTimeOffset` return converters without registration.
  - `Miss_RunsTheValueTypesModuleInitializer`: a type `Probed` whose registration is made by a `[ModuleInitializer]`
    method in the test assembly (a hand-written `internal static class ProbeRegistration { [ModuleInitializer] internal static void Init() => OptionalJsonConverters.Register<Probed>(); }`).
    `CreateConverter` finds it. The module initializer has already run in the test process, so the test pins that a
    miss probes and a hit is served. The probe itself is proven by the AOT consumer in Task 3, where the value type's
    assembly is not otherwise run.
  - Run: `green.sh "FullyQualifiedName~OptionalJsonConvertersTests"`. Expected: compile error (`OptionalJsonConverters`
    missing). Then, after an empty stub class, `UnregisteredType_Throws` fails.
- [ ] **GREEN.**
  - `OptionalJsonConverters` keeps a `ConcurrentDictionary<Type, Func<JsonConverter>>` of factories and a
    `ConcurrentDictionary<Type, bool>` of probed types. `Register<T>()` does
    `_ = _factories.TryAdd(typeof(T), static () => new OptionalJsonConverter<T>())`.
  - `TryCreate(valueType)`:
    1. A hit returns `factory()`.
    2. On a miss, if `!_probed.ContainsKey(valueType)`: call `RuntimeHelpers.RunModuleConstructor(valueType.Module.ModuleHandle)`,
       then `_probed.TryAdd(valueType, true)`. The type is marked only after the call returns: this is the race fix
       from the D3c review.
    3. Look again, else return null.
  - `OptionalJsonConverterFactory.CreateConverter` becomes
    `CreateKnownConverter(valueType) ?? OptionalJsonConverters.TryCreate(valueType) ?? throw new NotSupportedException($"'Optional<{valueType.FullName}>' has no JSON converter: reference Xpandables.Net in the project that uses it so that its converter is generated (or call OptionalJsonConverters.Register<{valueType.Name}>()).")`.
  - Delete `CreateDynamicConverter`, `MakeGenericType`, `Activator.CreateInstance`, the `[UnconditionalSuppressMessage]`
    and its now-unused usings. Update the remarks on `CreateKnownConverter`: the built-ins no longer need
    registration; other types are registered by the generator.
- [ ] Run `green.sh`. Expected: PASS. Any existing System.Net test that serialized a custom `Optional<T>` through the
  removed reflection path fails here: add `OptionalJsonConverters.Register<T>()` in that test's class constructor
  (Task 2's generator then makes the call redundant), and ledger each case.
- [ ] Commit "Build Optional<T> JSON converters from a registry instead of reflection (System.Net re-review)".

### Task 2: `OptionalJsonConverterGenerator`

**Files:** create `System.Generators/OptionalJsonConverterGenerator.cs`, `.Parser.cs`, `.Model.cs` and `.Emitter.cs`;
modify `System.Generators/AnalyzerReleases.Unshipped.md` (XOJ001); create test
`System.Generators.Tests/OptionalJsonConverterGeneratorTests.cs`; modify `System.Net.Tests/System.Net.Tests.csproj` (add
`<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`);
create test `System.Net.Tests/OptionalGeneratedConverterTests.cs`.

**Model:** `OptionalTypeModel(string TypeName, EquatableArray<DiagnosticInfo> Diagnostics)`. `TypeName` is fully
qualified (`SymbolDisplayFormat.FullyQualifiedFormat`), or empty when there is a diagnostic.

**Pipeline:**
- `context.SyntaxProvider.CreateSyntaxProvider(static (node, _) => node is GenericNameSyntax { Identifier.ValueText: "Optional", TypeArgumentList.Arguments.Count: 1 }, Parser.Parse)`
- then `.Where(model is not null)`, `.WithTrackingName("OptionalTypes")`, `.Collect().Combine(assemblyName)`.

`Parser.Parse`:
1. `semanticModel.GetSymbolInfo(node).Symbol` (else `GetTypeInfo(node).Type`) is an `INamedTypeSymbol` whose
   `OriginalDefinition` metadata name is `System.Optionals.Optional`1`, checked with
   `ToDisplayString() == "System.Optionals.Optional<T>"`. Otherwise return null. This is the gate: a compilation without
   that type never matches.
2. `T = TypeArguments[0]`. Return null when `T` is an `ITypeParameterSymbol` or contains one (walk the type arguments
   and array element types recursively, and nullable underlying types), or when `T` is one of the twelve built-ins:
   `int, long, short, float, double, decimal, ushort, byte, bool, System.DateTime, System.DateTimeOffset, System.Guid`.
3. When `T` or any type in it is not `compilation.IsSymbolAccessibleWithin(symbol, compilation.Assembly)` or is
   file-local, return a model with `XOJ001` at `node.GetLocation()`.
   - Descriptor: `new("XOJ001", "Optional<T> converter cannot be generated", "'Optional<{0}>' gets no generated JSON converter: generated code cannot access '{0}'", "Usage", DiagnosticSeverity.Warning, true)`.
4. Otherwise return `new OptionalTypeModel(T.ToDisplayString(FullyQualifiedFormat), default)`.

**Emitter:** one `OptionalJsonConverters.Registrations.g.cs`, emitted only when at least one type is registered. Report
every distinct diagnostic. Deduplicate by `TypeName`.

```csharp
// <auto-generated/>
#nullable disable

namespace System.Optionals.Generated
{
    /// <summary>Registers the Optional&lt;T&gt; JSON converters this assembly uses.</summary>
    internal static class {Identifiers.Safe(assemblyName)}OptionalJsonConverterRegistrations
    {
        [global::System.Runtime.CompilerServices.ModuleInitializer]
        internal static void Register()
        {
            global::System.Optionals.OptionalJsonConverters.Register<global::App.Money>();
        }
    }
}
```

- [ ] **RED tests** (`OptionalJsonConverterGeneratorTests`, `Run(source)` helpers copied from `DataValueGeneratorTests`).
  References: corlib, `System.Runtime`, `System.Collections`, `netstandard`, `typeof(System.Optionals.Optional<>).Assembly`
  and `typeof(System.Text.Json.JsonSerializer).Assembly`. Each case below is its own test method.
  - `PropertyFieldParameterReturnLocal_Register`: each position registers `Register<global::App.Money>()` exactly once;
    no errors in the output compilation.
  - `JsonSerializableArgument_Registers`: `[JsonSerializable(typeof(Optional<App.Money>))]` on a partial context.
  - `ComplexTypeArguments_Compile`: `Optional<List<Money>>`, `Optional<Point?>` (struct), `Optional<Outer.Inner>` and
    `Optional<string>` each register with their fully qualified names, and the output compiles with no errors.
  - `BuiltIns_Skipped`: `Optional<int>` and `Optional<Guid>` produce no source.
  - `OpenGeneric_Skipped`: `static Optional<T> Wrap<T>(T v)` and `class Box<T> { Optional<T> V; }` produce no source and
    no diagnostic.
  - `NoOptionalType_NothingEmitted`: a compilation without `System.Optionals` referenced but with a local
    `class Optional<T>` produces no source.
  - `PrivateNested_Xoj001`: `Optional<Holder.Secret>` with a private nested `Secret` reports XOJ001 (warning) and
    produces no source.
  - `GeneratedCode_HasNoWarnings`: no diagnostic of warning or higher in `.g.cs` trees.
  - `UnchangedInput_IsCached`: the `OptionalTypes` step is Cached or Unchanged after an unrelated tree is added.
  - Run: `green.sh "FullyQualifiedName~OptionalJsonConverterGeneratorTests"`. Expected: compile error
    (`OptionalJsonConverterGenerator` missing).
- [ ] **GREEN.** Implement the generator as specified above. Add XOJ001 to `AnalyzerReleases.Unshipped.md` as
  `XOJ001 | Usage | Warning | Optional<T> converter cannot be generated`.
- [ ] **Runtime test** (`System.Net.Tests/OptionalGeneratedConverterTests.cs`, with the analyzer reference added to the
  test csproj). Declare `public readonly record struct Money(decimal Amount)`, `public sealed record Tag(string Name)`
  and `public sealed record Order(Optional<Money> Total, Optional<Tag> Label)`, plus a context:

  ```csharp
  [JsonSourceGenerationOptions(Converters = [typeof(OptionalJsonConverterFactory)])]
  [JsonSerializable(typeof(Order))]
  internal sealed partial class GeneratedOptionalContext : JsonSerializerContext;
  ```

  `Order_RoundTrips`: serialize `new Order(Optional.Some(new Money(12.5m)), Optional.Empty<Tag>())` with
  `GeneratedOptionalContext.Default.Order`. The JSON is `{"Total":{"Amount":12.5},"Label":null}`, and deserializing it
  gives an equal order (`Optional.Some<T>(T)` and `Optional.Empty<T>()` are declared in
  `System.Net/Optionals/OptionalFactory.cs`).
- [ ] `green.sh` → PASS. Commit "Generate Optional<T> JSON converter registrations (System.Net re-review)".

### Task 3: Flow the generators with Xpandables.Net; AOT consumer

**Files:** modify `System.Net/System.Net.csproj` (add
`<ItemGroup><ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" /></ItemGroup>`);
create workspace `flow.sh`, `flow-probe/`, `flow-empty/`.

- [ ] Add the reference. Run `green.sh`.
  - Expected: PASS, with 0 warnings in System.Net: the generators now run on System.Net itself.
  - Its own `[JsonSerializable(typeof(Optional<string>))]` registers `Optional<string>` in System.Net, which is harmless.
  - Any XSR001/XCT diagnostic from `ServiceRegistrationGenerator` on System.Net's own types is a finding: ledger it and
    fix it within System.Net.
- [ ] **Flow check (`flow.sh`)**, run in the SDK container:
  1. Pack `System.Generators` and `System.Net` to `/feed`, and check that the Xpandables.Net nuspec contains
     `<dependency id="Xpandables.Generators" version="10.1.0" include="All" />`.
  2. `flow-empty`: a console app with `PackageReference Include="Xpandables.Net" Version="10.1.0"` and an empty
     `Program.cs`. Its build has 0 warnings and no Xpandables-generated source.
  3. `flow-probe`: a `PublishAot` console app with `[JsonSerializable(typeof(Order))]`, where
     `record Order(Optional<Money> Total)` and `Money` is a custom struct, plus the factory in its source-generation
     options. It serializes and deserializes an order, prints the JSON and exits 0 when equal.
     `dotnet publish -r linux-x64` reports 0 IL warnings, and the binary runs with rc 0.
  4. Copy the probe directories to `/tmp` so the repo's `Directory.Build.props` doesn't apply, as D3c's `flow.sh` did.
- [ ] README: in "Service discovery (source-generated)", replace the manual `PackageReference ... PrivateAssets="all"`
  install with "Xpandables.Net brings Xpandables.Generators; nothing to install".
- [ ] Commit "Flow Xpandables.Generators with Xpandables.Net (System.Net re-review)". The ledger records the flow result.

### Task 4: `DefaultJsonSerializerContext` requires a resolver

**Files:** modify `System.Net/DefaultJsonSerializerContext.cs` and `System.Net/IJsonSerializerContextExtensions.cs`
(verify `GetReadOnlyTypeInfo` resolves through the context); test `System.Net.Tests/DefaultJsonSerializerContextTests.cs` (new).

- [ ] **RED tests:**
  - `NoResolver_Throws`: `new DefaultJsonSerializerContext(new JsonSerializerOptions { Converters = { new OptionalJsonConverterFactory() } })`
    throws `InvalidOperationException`, and the message contains `TypeInfoResolverChain`.
  - `WithChain_Resolves`: options with `TypeInfoResolverChain = { ResultJsonContext.Default, OptionalJsonContext.Default }`
    construct, and `ResolveJsonTypeInfo(typeof(Optional<int>))` returns metadata.
  - `GetReadOnlyTypeInfo_UsesTheContext`: through a context built with the chain, `GetReadOnlyTypeInfo` returns the same
    `JsonTypeInfo.Type`.
  - Run `green.sh "FullyQualifiedName~DefaultJsonSerializerContextTests"`. Expected: `NoResolver_Throws` fails.
- [ ] **GREEN:** in the constructor, after the null check:
  `if (serializerOptions.TypeInfoResolver is null) throw new InvalidOperationException("The JsonSerializerOptions have no TypeInfoResolver: add a source-generated context, for example options.TypeInfoResolverChain.Add(AppJsonContext.Default), and ResultJsonContext.Default, OptionalJsonContext.Default, ElementCollectionContext.Default or StateContext.Default for the library types you serialize. Set TypeInfoResolver = new DefaultJsonTypeInfoResolver() only to opt into reflection-based JSON.");`.
  If `GetReadOnlyTypeInfo` calls `SerializerOptions.GetTypeInfo` directly, route it through `ResolveJsonTypeInfo`.
- [ ] Search the other libraries (`grep -rn "DefaultJsonSerializerContext\|AddXJsonSerializerContext()" --include=*.cs`)
  and add a `pending-adjustments.md` row for each place that builds the context over resolver-less options.
- [ ] `green.sh` → PASS. Commit "Require a JSON type-info resolver in DefaultJsonSerializerContext (System.Net re-review)".

### Task 5: Cleanups

**Files:** `System.Net/LazyResolved.cs`, `System.Net/Collections/ElementEntry.cs`, `System.Net/Results/ResultExtensions.cs`,
`System.Net/TextCryptography.cs`.

- [ ] Remove `[DynamicallyAccessedMembers(...)]` from `LazyResolved<T>`, and its `using` if now unused.
- [ ] Remove `[JsonSerializable(typeof(ElementEntryJsonConverterFactory))]` from `ElementEntry.cs`. Keep
  `ElementEntryJsonConverterTests` green: it covers the converter.
- [ ] Replace `Enum.IsDefined(typeof(HttpStatusCode), x)` with `Enum.IsDefined((HttpStatusCode)x)` at both sites.
- [ ] Delete `using System.Reflection;` in `TextCryptography.cs`.
- [ ] `green.sh` → PASS: 0 warnings, and existing tests cover the behavior. These are refactors with no behavior change,
  so there is no RED step; ledger that. Commit "Remove leftover annotations and usings (System.Net re-review)".

### Task 6: Documentation

- [ ] `System.Net/README.md`:
  - remove the `services.AddXLazyResolved()` sample;
  - replace "extend `partial class ResultJsonContext`" with the resolver-chain pattern
    (`options.TypeInfoResolverChain.Add(AppJsonContext.Default); options.TypeInfoResolverChain.Add(ResultJsonContext.Default);`);
  - add an `Optional<T>` JSON note: converters are generated for every `Optional<T>` your code names, XOJ001 applies,
    and the manual `Register<T>()` is available;
  - update the AOT section: generated (service registration, cache types, `Optional<T>` converters), annotated
    (decorators, as Microsoft DI activates types), and JIT and AOT behave the same.
- [ ] `System.Generators/README.md`: the `Optional<T>` generator and `XOJ001`.
- [ ] BREAKING-CHANGES `## 10.1.0`: one entry per row of the spec's breaking-changes table, each with Before/After,
  **Why** and **Migration**.
- [ ] MIGRATION "Migrating to Xpandables.Net 10.1.0": the same rows.
- [ ] CHANGELOG `### Xpandables.Net — generators re-review` and `### Xpandables.Generators` entries.
- [ ] Commit "Document the System.Net generators re-review".

### Task 7: Final verification and review

- [ ] Run `green.sh` and `flow.sh`. Expected: 0 IL warnings and run rc 0.
- [ ] `grep -rn "UnconditionalSuppressMessage\|MakeGenericType\|Activator.CreateInstance" System.Net` finds nothing.
- [ ] List the public API diff (`git diff master -- System.Net` on public declarations) for the reviewer. There is no
  snapshot project.
- [ ] Final review on the most capable model: spec, plan, Review Focus, ledger rulings, read-only rules. Then the fix
  pass, the ledger, the memory update, and finishing-a-development-branch.
