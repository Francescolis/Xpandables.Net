# AotProbe

The ahead-of-time acceptance gate for the nine AOT-compatible shipped libraries.

Every AOT-compatible library sets `IsAotCompatible=true`, from the repository-root `Directory.Build.props`. That property only enables the analyzers for the library's own source — it
says nothing about whether a consumer can publish an application that calls into it. This project is
that consumer: it references all nine packages, exercises their public entry points, and is published
with `PublishAot` so ILCompiler analyses the whole program.

`System.EntityFramework` and `AspNetCore.Mvc` are deliberately outside the gate and do not claim AOT
compatibility: EF Core compiles queries at run time, and ASP.NET Core MVC is not supported with Native AOT.
`System.Generators` is a `netstandard2.0` Roslyn generator that runs inside the compiler, never in a published
application; the probes reference it as an analyzer, so its generated code is part of what they publish.

It is deliberately **not** part of `Xpandables.Net.slnx`. It is a verification tool rather than a
shipped artifact, and it has to be published for a specific runtime identifier rather than built
alongside the solution.

## Acceptance criteria

1. Zero trim (`IL2xxx`), AOT (`IL3xxx`) and Xpandables generator warnings.
2. The published native binary runs the exercise to completion and exits `0`.

`TrimmerSingleWarn=false` is set so each warning is attributed to its own call site. Without it the
toolchain collapses them into one warning per assembly, and a single unsafe call disappears into the
summary.

This runs in CI as the `aot` job in `.github/workflows/CI.yml`, which fails the build on any trim, AOT or
generator warning and then executes the published binary, so a regression fails the build that
introduces it.

## Running it

```powershell
dotnet publish AotProbe/AotProbe.csproj -r win-x64 -c Release -p:TrimmerSingleWarn=false
.\AotProbe\bin\Release\net11.0\win-x64\publish\AotProbe.exe
```

Check the exit code of the publish itself, not just the warning list — see below.

### If that fails with "Platform linker not found"

This failure is worse than it looks: ILCompiler never runs, so the command emits **no analysis at
all**. An empty warning list from a failed publish is not a clean result.

The usual cause is a missing or incomplete "Desktop development with C++" workload. On this machine
the workload is partially installed — `link.exe`, the Windows 11 SDK and the MSVC `lib\x64` toolset are
all present, but `VC\Auxiliary\Build\vcvarsall.bat` is missing, so `VsDevCmd.bat`, `vcvars64.bat` and
ILCompiler's own `findvcvarsall.bat` cannot produce a linker environment. The symptom is
`'vswhere.exe' is not recognized`, followed by `MSB3073 ... exited with code 123`.

Repairing the Visual Studio installation is the right fix. Until then, supply the environment
directly and tell ILCompiler to use it (adjust the two version numbers to match the machine):

```powershell
$msvc = "C:\Program Files\Microsoft Visual Studio\18\Enterprise\VC\Tools\MSVC\14.51.36231"
$sdk  = "C:\Program Files (x86)\Windows Kits\10\Lib\10.0.26100.0"
$env:PATH = "$msvc\bin\Hostx64\x64;$env:PATH"
$env:LIB  = "$msvc\lib\x64;$sdk\um\x64;$sdk\ucrt\x64"

dotnet publish AotProbe/AotProbe.csproj -r win-x64 -c Release `
    -p:PublishAot=true -p:TrimmerSingleWarn=false -p:IlcUseEnvironmentalTools=true
```

### Trim-only fallback

Where no C++ toolchain is available at all, ILLink still gives whole-program trim analysis:

```powershell
dotnet publish AotProbe/AotProbe.csproj -r win-x64 -c Release `
    -p:PublishAot=false -p:PublishTrimmed=true -p:SelfContained=true -p:TrimmerSingleWarn=false
```

This catches `IL2026`/`IL2055`/`IL2067`/`IL2075` but **not** `IL3050`, so it is a weaker gate.

## What the stages cover

Two stages run whole flows, as `mediator`, `events`, `rests` and `aspnetcore` do:

- `handler-behaviors` sends a request, a stream and a paged stream with `int` responses through the built-in
  exception, authorization and caching behaviors, registered first with the closed overloads, then with the generated
  `AddXAotProbeHandlers()` (the built-ins follow the probe requests' markers and exception handlers): a cached
  response, its removal through `IRequestCache`, a refused role, every stream authorized, and failures recovered by
  exception handlers (a value, a last stream item, a one-item page). Value types matter: each one is a distinct
  generic instantiation under Native AOT.
- `idempotency-sqlite` sends an idempotent command twice through the generated idempotency and unit-of-work behaviors
  on in-memory SQLite (`DataIdempotencyStore`, a `Result<int>` stored and replayed through its source-generated
  `JsonTypeInfo`), then purges: the live entry is kept, and once expired it is removed.
- `data-sqlite` runs Xpandables.Data on in-memory SQLite (`Microsoft.Data.Sqlite`, the probe's one package reference).
  It goes through `AddXData` and a `[DataRecord]`: insert, query, constructor projection, then a stale
  `[ConcurrencyCheck]` update that must throw `DBConcurrencyException`. It translates and executes SQL with `decimal`
  predicates and selectors (a computed value included), a bound compiled query, and a join filtered through the
  joined-entity overloads. It runs a joined transaction (a participant, and a savepoint that rolls back) and a
  participant's rollback that makes the outer commit throw, and checks the `Xpandables.Data` spans, durations and tags.
- `sagas-sqlite` registers a saga through `AddXSaga<TSaga>()` (its builder's generic methods close the inbox consumers)
  and relays two orders in process through the outbox and the inbox on in-memory SQLite, one completed and one
  compensated; then it reads the store (counts, history, a paged query), draws the definition and runs the test harness.
- `sagas-operations` maps `MapXSagaOperations` and `MapXEventOperations` on Kestrel behind an authorization policy (a
  header scheme), and checks a refused anonymous call, the definitions, the Mermaid diagram, the instances, the outbox
  counts and a 404: plain request delegates writing source-generated JSON.

## The web probe (AotProbe.Web)

`AotProbe.Web` is the same gate for a web application: a minimal API app built on Xpandables.AspNetCore.Net, which
this console probe cannot be (the Request Delegate Generator only runs in a Web SDK project). It maps its routes
through the generated `AddXMinimalEndpointRoutesGenerated()` (constructor injection), answers through
`WithXResultSupport()` / `WithXValidationSupport()` (text, JSON, 201, 400 and 404 problem details) and streams a paged
sequence through `WithXAsyncPagedSupport<T>()`, reads the `Idempotency-Key` header into a command through
`WithXIdempotencySupport()` and the generated setter (a replayed payment, and 400 without the header; its store is an
in-memory `IIdempotencyStore` with a no-op purge, `DataIdempotencyStore` being exercised by the console probe's
`idempotency-sqlite` stage), and sends
requests through the mediator with the `Validation` and `DataUnitOfWork` behaviors closed by the generated
`AddXAotProbeWebHandlers(...)`. CI publishes it next to this probe, gates both logs on the same warnings and runs
both binaries; it exits with 0 only when every answer is the expected one.

```bash
dotnet publish AotProbe.Web/AotProbe.Web.csproj -r win-x64 -c Release -p:TrimmerSingleWarn=false
```

## Two limits worth knowing

**Coverage of this probe is the coverage of the gate.** The trimmer removes code the probe never
calls, and removed code emits no warnings. Whenever a library gains a public entry point, add an
exercise here — otherwise that path is unverified and the silence is meaningless.

**`UnconditionalSuppressMessage` is invisible to the compiler by construction.** A suppression whose
justification does not hold (`Justification = "<Pending>"`, for instance) converts a build-time break
into a runtime one. No gate can find those. Only reading the code can.
