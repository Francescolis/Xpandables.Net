# System.Rests (Xpandables.Rests) — R2 backlog

R1 (2026-09-30, spec `docs/superpowers/specs/2026-09-30-system-rests-r1-design.md`) made Xpandables.Rests build on the
10.1.0 libraries, flow Xpandables.Generators and drop every reflection path. R2 is the owner's second part: read-only
review passes over correctness, performance and duplication, then their fixes (every finding fixed, minors included).

## Known candidates (found during R1)

- `RestClient` answers an interceptor abort with 408 (Request Timeout), which is not a timeout.
- `AddXRestClient` registers the request and response factories with `AddSingleton` rather than `TryAdd`: a factory
  registered first is shadowed.
- `RestRequestDefinition.Resolve` allocates three read-only dictionary views per send.

## Passes

1. Correctness: request composition (every composer, locations, content types), response composition (failure,
   content, no content, result, stream, paged), the client's error paths, interceptors, authorization handler.
2. Performance: allocations on the request/response path, header and query building, streaming (buffering, disposal).
3. Duplication: composers, `RestSettings` versus System.Net helpers, DI registrations.

## Closed

Closed by R2 (2026-10-01), spec `docs/superpowers/specs/2026-10-01-system-rests-r2-design.md`, plan
`docs/superpowers/plans/2026-10-01-system-rests-r2.md`: the three known candidates and every finding of the three passes
are fixed.
