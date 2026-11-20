# Xpandables.Net

Xpandables.Net is a modular .NET 11 library collection for data access, event-driven applications, request handling, validation, REST clients, asynchronous paging, and ASP.NET Core integration.

## Projects

| Project | Package | Description |
|---|---|---|
| [System.Net](./System.Net/README.md) | `Xpandables.Net` | Result types, optionals, collections, JSON helpers, caching, states, and shared utilities |
| [System.Generators](./System.Generators/README.md) | `Xpandables.Generators` | Roslyn source generators and analyzers that give every library its registrations, metadata and plumbing at compile time |
| [System.Handlers](./System.Handlers/README.md) | `Xpandables.Handlers` | Mediator, request, stream and paged-stream handlers, pipeline behaviors (exception, authorization, caching), command idempotency contracts, and tracing and metrics |
| [System.Validations](./System.Validations/README.md) | `Xpandables.Validations` | DataAnnotations validators generated at compile time, validator resolution, and expression-based specifications |
| [System.AsyncPaged](./System.AsyncPaged/README.md) | `Xpandables.AsyncPaged` | Async enumerable pagination, cursor pagination, paged LINQ operators, and JSON streaming |
| [System.Data](./System.Data/README.md) | `Xpandables.Data` | Provider-aware ADO.NET repositories, SQL builders, compiled queries, stored procedures, units of work, transactions, and telemetry |
| [System.Events](./System.Events/README.md) | `Xpandables.Events` | In-process events, event sourcing and aggregates with gap-free global reads and durable subscriptions, an ordered outbox relay and an inbox, dead letters, retention, health checks, and tracing and metrics |
| [System.Sagas](./System.Sagas/README.md) | `Xpandables.Sagas` | Distributed sagas over the outbox and the inbox: orchestrated, observed and hybrid sagas, state machines, parallel steps, compensation, timeouts, retries, auditing, operations, and tracing and metrics |
| [System.EntityFramework](./System.EntityFramework/README.md) | `Xpandables.EntityFramework` | Entity Framework Core context with timestamps and soft delete, repositories, and units of work |
| [System.Rests](./System.Rests/README.md) | `Xpandables.Rests` | Attribute-based REST requests, response composition, JSON Patch, streaming, and resilience |
| [AspNetCore.Net](./AspNetCore.Net/README.md) | `Xpandables.AspNetCore.Net` | ASP.NET Core minimal API integration: results, problem details, validation, routing, event context, and startup services |
| [AspNetCore.AsyncPaged](./AspNetCore.AsyncPaged/README.md) | `Xpandables.AspNetCore.AsyncPaged` | ASP.NET Core streaming results and endpoint filters for async paged data |
| [AspNetCore.Sagas](./AspNetCore.Sagas/README.md) | `Xpandables.AspNetCore.Sagas` | ASP.NET Core operations endpoints of the sagas: query, history, cancel, retry, definition diagrams, behind an authorization policy |
| [AspNetCore.Mvc](./AspNetCore.Mvc/README.md) | `Xpandables.AspNetCore.Mvc` | ASP.NET Core MVC integration: controller result filters, model-state conversion, and options |

Every library except `Xpandables.EntityFramework` and `Xpandables.AspNetCore.Mvc` is trimming and Native AOT
compatible (`Xpandables.Generators` runs in the compiler, never in the application).
[AotProbe](./AotProbe/README.md) is the Native AOT acceptance gate that publishes a console and a web application using
them.

## Documentation

| Document | Content |
|---|---|
| [CHANGELOG.md](./CHANGELOG.md) | What each package provides, per release |
| [ARCHITECTURE.md](./ARCHITECTURE.md) | Design principles and the structure of the core libraries |
| [RESULT_PATTERN.md](./RESULT_PATTERN.md) | The `Result` / `Result<TValue>` API reference |
| [SECURITY.md](./SECURITY.md) | Parameterized SQL, safe query sources, and reporting security issues |

## Requirements

- .NET 11 SDK (11.0.100 or later)
- A compatible database provider when using `Xpandables.Data`
- ASP.NET Core when using the ASP.NET Core packages

## Build and Test

```bash
dotnet restore Xpandables.Net.slnx
dotnet build Xpandables.Net.slnx
dotnet test Xpandables.Net.slnx
```

On a Linux distribution whose crypto policy forbids SHA-1 signatures (Fedora and its derivatives), the strong-name
signing of the packages fails with `invalid digest`; allow it for the build process only, without changing the system
policy:

```bash
OPENSSL_ENABLE_SHA1_SIGNATURES=1 dotnet build Xpandables.Net.slnx -p:UseSharedCompilation=false
```

`UseSharedCompilation=false` keeps the compiler in the build process, so it sees the variable (a compiler server started
earlier would not).

Each package README documents its public API and setup requirements. Package projects target .NET 11
(`Xpandables.Generators` targets `netstandard2.0`, as Roslyn analyzers do) and publish Apache-2.0 licensed NuGet
packages, packed on Release builds.

## License

Apache License 2.0. See [LICENSE.txt](./LICENSE.txt).
