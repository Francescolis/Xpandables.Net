# AotProbe

The ahead-of-time acceptance gate for the nine AOT-compatible shipped libraries.

Every library sets `IsAotCompatible=true`, now from the repository-root `Directory.Build.props` rather
than one line per project. That property only enables the analyzers for the library's own source — it
says nothing about whether a consumer can publish an application that calls into it. This project is
that consumer: it references all nine packages, exercises each public entry point, and is published
with `PublishAot` so ILCompiler analyses the whole program.

`System.EntityFramework` is deliberately outside the gate and does not claim AOT compatibility: EF Core
compiles queries at run time. `System.Generators` is a `netstandard2.0` Roslyn generator that
runs inside the compiler, never in a published application.

It is deliberately **not** part of `Xpandables.Net.slnx`. It is a verification tool rather than a
shipped artifact, and it has to be published for a specific runtime identifier rather than built
alongside the solution.

## Acceptance criteria

1. Zero trim (`IL2xxx`) and AOT (`IL3xxx`) warnings, and no Xpandables generator warning.
2. The published native binary runs the exercise to completion and exits `0`.

`TrimmerSingleWarn=false` is set so each warning is attributed to its own call site. Without it the
toolchain collapses them into one warning per assembly, and a single unsafe call disappears into the
summary.

This runs in CI as the `aot` job in `.github/workflows/CI.yml`, which fails the build on any warning
matching `warning (IL[23]\d{3}|X[A-Z]{2}\d{3}|HNR\d{3})` and then executes the published binary. Before that job existed the gate was
manual, so nothing prevented a regression between runs.

## Stages

Each stage runs under a 30-second timeout and prints `[name] ok`:

| Stage | Covers |
|---|---|
| `mediator` | typed, resolver-based, stream and paged dispatch |
| `events` | in-process publish/subscribe |
| `async-paged`, `paged-json`, `cursor` | paged enumeration, paged LINQ, JSON round trip, cursor tokens |
| `data`, `data-predicates`, `data-compiled` | scalar mapping, dialects, predicate composition, compiled queries (generic, generated and hand-registered arguments) |
| `data-sqlite` | on an in-memory SQLite database: SQL builder inserts, batch insert, a bound compiled query and a count, run through `DataConnectionScope` and read with the scalar mapper |
| `data-leases` | on a SQLite database file: a scope from `DataConnectionScopeFactory` leasing from the provider's `DbDataSource` — a transaction on one pinned connection that refuses an overlapping lease, then concurrent counts on connections of their own |
| `data-joins` | on an in-memory SQLite database: a left self-join filtered on its joined side, as the outbox claim does, combined with a base predicate; predicates over two different joined entities refused with `NotSupportedException` |
| `events-sqlite` |the shipped SQLite event tables, and an outbox row written and read through the SQL builder |
| `rests`, `rests-client` | request composers, and a real `IRestClient` send over an in-memory handler with source-generated JSON |
| `optional-json`, `validations` | `Optional<T>` converters, validator registrations, specifications |
| `aspnetcore` | `ResultMiddleware` and `ResultEndpointValidator` on a `DefaultHttpContext` |

Entity materialisation (`DataRepository`, `DataUnitOfWork`) and the event stores built on it are not exercised:
they map rows reflectively and are annotated `RequiresUnreferencedCode` until the entity generator replaces
that path. The outbox store, annotated `RequiresDynamicCode`, is out for the same reason.

## Running it

```powershell
dotnet publish AotProbe/AotProbe.csproj -r win-x64 -c Release -p:TrimmerSingleWarn=false
.\AotProbe\bin\Release\net10.0\win-x64\publish\AotProbe.exe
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

## Two limits worth knowing

**Coverage of this probe is the coverage of the gate.** The trimmer removes code the probe never
calls, and removed code emits no warnings. Whenever a reflection hazard is dismantled, add an
exercise here — otherwise the fix is unverified and the silence is meaningless.

**`UnconditionalSuppressMessage` is invisible to the compiler by construction.** That is precisely
what made the original `Justification = "<Pending>"` suppressions dangerous: they converted a
build-time break into a runtime one. No gate can find those. Only reading the code can.
