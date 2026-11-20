# WasmProbe

The browser acceptance gate for the five client libraries: Xpandables.Net, Xpandables.AsyncPaged, Xpandables.Handlers,
Xpandables.Rests and Xpandables.Validations.

## Why it exists

The shipped libraries are compiled with .NET 11 runtime async (`runtime-async=on`, `Directory.Build.targets`): the
runtime, not the compiler, suspends and resumes their async methods. The Mono runtime of browser applications (Blazor
WebAssembly) cannot execute such a method — it does not throw, it hangs ([dotnet/runtime#137984](https://github.com/dotnet/runtime/issues/137984)).

So the client libraries' packages carry a second build of the assembly, from the same sources and with the same public
API, compiled without runtime async:

```
lib/net11.0/Xpandables.Net.dll                      runtime async: servers, console, Native AOT
runtimes/browser-wasm/lib/net11.0/Xpandables.Net.dll  no runtime async: browser applications (Mono)
```

NuGet selects `runtimes/browser-wasm/` for an application restored for the `browser-wasm` runtime identifier, which
every Blazor WebAssembly application is, and `lib/` everywhere else. The server-only libraries (Data, EntityFramework,
Events, AspNetCore.*) have no browser build.

This probe is the consumer that proves it: a .NET WebAssembly application (`Microsoft.NET.Sdk.WebAssembly`, the SDK of
Blazor WebAssembly, on the Mono runtime) that references the **packages** — not the projects, because what it checks is
the packaging — and calls async code of each client library.

It is deliberately **not** part of `Xpandables.Net.slnx`, like AotProbe.

## Acceptance criteria

The probe prints `WASM probe: all exercises completed.` and exits `0`. A hang (stopped by the timeout) or any other exit
code is a failure.

This runs in CI as the `wasm` job in `.github/workflows/CI.yml`.

## Running it

Pack the client libraries into the repository's pack output folder (`../Nugets`, read by `WasmProbe/nuget.config`),
publish the probe, and run it with Node.js 22 or later (the .NET 11 `dotnet.js` does not load on Node.js 20):

```bash
for project in System.Net System.AsyncPaged System.Handlers System.Rests System.Validations System.Generators; do
  dotnet pack "$project/$project.csproj" -c Release -p:GeneratePackageOnBuild=false -o ../Nugets
done
dotnet publish WasmProbe/WasmProbe.csproj -c Release -o wasmprobe-publish
cd wasmprobe-publish/wwwroot && node main.mjs
```

Without a local Node.js, run it in a container:

```bash
docker run --rm -v "$PWD/wasmprobe-publish/wwwroot:/app:ro" -w /app node:24-slim node main.mjs
```

The probe restores into its own package folder (`obj/packages`), so a re-packed 11.0.0 is never shadowed by an earlier
copy of the same version.

## A project reference does not get the browser build

The browser build is a packaging asset. A browser application that references the library **projects**
(`ProjectReference`) instead of the packages compiles them with runtime async and hangs on Mono: reference the packages,
or build the referenced projects with `-p:UseRuntimeAsync=false`.
