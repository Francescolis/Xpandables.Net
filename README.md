# Xpandables.Net

Xpandables.Net is a modular .NET 10 library collection for data access, event-driven applications, request handling, validation, REST clients, asynchronous paging, and ASP.NET Core integration.

## Projects

| Project | Package | Description |
|---|---|---|
| [System.Net](./System.Net/README.md) | `Xpandables.Net` | Result types, optionals, collections, JSON helpers, caching, states, and shared utilities |
| [System.Data](./System.Data/README.md) | `Xpandables.Data` | Provider-aware ADO.NET repositories, SQL builders, specifications, transactions, and mapping |
| [System.EntityFramework](./System.EntityFramework/README.md) | `Xpandables.EntityFramework` | Entity Framework Core context, repositories, and units of work |
| [System.Events](./System.Events/README.md) | `Xpandables.Events` | In-process events, domain events, event stores, aggregates, outbox/inbox, and scheduling |
| [System.Handlers](./System.Handlers/README.md) | `Xpandables.Handlers` | Mediator, request handlers, stream handlers, and pipeline behaviors |
| [System.Generators](./System.Generators/README.md) | `Xpandables.Generators` | AOT-friendly source generators: handler registration and mediator dispatch, compiled-query argument types |
| [System.Rests](./System.Rests/README.md) | `Xpandables.Rests` | Attribute-based REST requests, response composition, streaming, patching, and resilience |
| [System.Validations](./System.Validations/README.md) | `Xpandables.Validations` | DataAnnotations validators and expression-based specifications |
| [System.AsyncPaged](./System.AsyncPaged/README.md) | `Xpandables.AsyncPaged` | Async enumerable pagination, cursor pagination, LINQ, and JSON support |
| [AspNetCore.Net](./AspNetCore.Net/README.md) | `Xpandables.AspNetCore.Net` | ASP.NET Core result, routing, event-context, validation, MVC, and startup integration |
| [AspNetCore.AsyncPaged](./AspNetCore.AsyncPaged/README.md) | `Xpandables.AspNetCore.AsyncPaged` | ASP.NET Core streaming results and endpoint filters for async paged data |

## Requirements

- .NET 10 SDK
- A compatible database provider when using `Xpandables.Data`
- ASP.NET Core when using the ASP.NET Core packages

## Build and Test

```bash
dotnet restore Xpandables.Net.slnx
dotnet build Xpandables.Net.slnx
dotnet test Xpandables.Net.slnx
```

Each package README documents its public API and setup requirements. Package projects target .NET 10 and publish Apache-2.0 licensed NuGet packages.

## License

Apache License 2.0. See [LICENSE](./LICENSE).
