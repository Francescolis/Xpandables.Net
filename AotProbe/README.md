# AotProbe

The ahead-of-time acceptance gate for the seven shipped libraries.

Every library sets `IsAotCompatible=true`. That property only enables the analyzers for the library's
own source — it says nothing about whether a consumer can publish an application that calls into it.
This project is that consumer: it references all seven packages, exercises each public entry point,
and is published with `PublishAot` so ILCompiler analyses the whole program.

It is deliberately **not** part of `Xpandables.Net.slnx`. It is a verification tool rather than a
shipped artifact, and it has to be published for a specific runtime identifier rather than built
alongside the solution.

## Acceptance criteria

1. Zero `IL2026` / `IL3050` / `IL2055` / `IL2067` / `IL2075` warnings.
2. The published native binary runs the exercise to completion and exits `0`.

`TrimmerSingleWarn=false` is set so each warning is attributed to its own call site. Without it the
toolchain collapses them into one warning per assembly, and a single unsafe call disappears into the
summary.

## Running it

```powershell
dotnet publish AotProbe/AotProbe.csproj -r win-x64 -c Release -p:TrimmerSingleWarn=false
.\AotProbe\bin\Release\net10.0\win-x64\publish\AotProbe.exe
```

### If that fails with "Platform linker not found"

This failure is worse than it looks: ILCompiler never runs, so the command emits **no analysis at
all**. An empty warning list from a failed publish is not a clean result.

The usual cause is a missing or incomplete "Desktop development with C++" workload. On this machine
the workload is partially installed — `link.exe` and the Windows 11 SDK are present, but
`VC\Auxiliary\Build\vcvarsall.bat` is missing and the MSVC toolset ships only its `lib\onecore`
variant, with no `lib\x64`. As a result `VsDevCmd.bat`, `vcvars64.bat` and ILCompiler's own
`findvcvarsall.bat` all fail to produce a usable linker environment.

Repairing the Visual Studio installation is the right fix. Until then, supply the environment
directly and tell ILCompiler to use it (adjust the two version numbers to match the machine):

```powershell
$msvc = "C:\Program Files\Microsoft Visual Studio\18\Enterprise\VC\Tools\MSVC\14.51.36231"
$sdk  = "C:\Program Files (x86)\Windows Kits\10\Lib\10.0.26100.0"
$env:PATH = "$msvc\bin\Hostx64\x64;$env:PATH"
$env:LIB  = "$msvc\lib\onecore\x64;$sdk\um\x64;$sdk\ucrt\x64"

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
