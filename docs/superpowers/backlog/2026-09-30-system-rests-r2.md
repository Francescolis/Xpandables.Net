# System.Rests (Xpandables.Rests) — R2 backlog

R1 (2026-09-30, spec `docs/superpowers/specs/2026-09-30-system-rests-r1-design.md`) made Xpandables.Rests build on the
10.1.0 libraries, flow Xpandables.Generators and drop every reflection path. R2 is the owner's second part: read-only
review passes over correctness, performance and duplication, then their fixes (every finding fixed, minors included).

## Known candidates (found during R1)

- A request with no composable part (a plain `IRestRequest`, e.g. `GET /health`) is refused by `RestRequestFactory`
  ("No request builder found"): the base message (method, path, Accept) is enough to send it.
- `IRestStream(Paged)DeserializerFactory` and `IRestStream(Paged)DeserializerProvider` are two layers doing one lookup
  (the provider only forwards to the factory).
- `RestClient` answers an interceptor abort with 408 (Request Timeout), which is not a timeout.

## Passes

1. Correctness: request composition (every composer, locations, content types), response composition (failure,
   content, no content, result, stream, paged), the client's error paths, interceptors, authorization handler.
2. Performance: allocations on the request/response path, header and query building, streaming (buffering, disposal).
3. Duplication: composers, the factory/provider layering, `RestSettings` versus System.Net helpers, DI registrations.
