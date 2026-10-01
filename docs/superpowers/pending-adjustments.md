# Pending adjustments

Breakages in other libraries of the repository caused by the 10.1.0 reviews of System.Net (Xpandables.Net),
System.AsyncPaged (Xpandables.AsyncPaged), System.Handlers (Xpandables.Handlers) and System.Data (Xpandables.Data). A review does not edit other projects: each row below is fixed during
the review of the library that owns the location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|
| AotProbe | AotProbe/Program.cs:95-130 | Covers neither the built-in behaviors with value-type responses nor the generated registration | Dispatch `int` requests, an `int` stream and a paged stream with the built-ins registered through the closed overloads and through the generated `AddXAotProbeHandlers(HandlerBehaviors.Exception \| HandlerBehaviors.Authorization \| HandlerBehaviors.Caching)`; publish (0 IL warnings) and run |
| AotProbe | AotProbe/Program.cs | Does not exercise Xpandables.Data 10.1.0 under Native AOT | Cover `BuildSelect`/`BuildCount` with a `decimal` predicate (`p => p.Price > 15m`, `Select(p => p.Price * 2)`), a repository query and a unit of work (blocked until System.Events builds, see above) |
| AotProbe | AotProbe/Program.cs | Xpandables.Data 10.1.0 (D2) adds `AddXData`, joined transactions, savepoints and telemetry, none probed | Probe `AddXData` over SQLite, a joined transaction with a savepoint, and the `Xpandables.Data` ActivitySource/Meter (blocked until System.Events builds) |
| AotProbe | AotProbe/Program.cs | Xpandables.Data 10.1.0 (D3a): records, update/delete by entity and projections are generated or compiled from the selector; nothing probed yet (blocked until System.Events builds) | Probe a `[DataRecord]` entity (insert, query, constructor projection, `UpdateAsync` with a stale `[ConcurrencyCheck]` version → `DBConcurrencyException`) with 0 IL warnings; the D3a workspace probe `flow-probe` is the template |
