# Pending adjustments

Breakages in other libraries of the repository caused by the 10.1.0 reviews of System.Net (Xpandables.Net),
System.AsyncPaged (Xpandables.AsyncPaged), System.Handlers (Xpandables.Handlers) and System.Data (Xpandables.Data). A review does not edit other projects: each row below is fixed during
the review of the library that owns the location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|

Every row is closed (2026-10-02, AotProbe data and handler-behavior probes). A later review adds rows here again.

## Deferred by the .NET 11 migration

| Project | Location | What | Restore when |
|---|---|---|---|
| System.Data.IntegrationTests | `KeysetPagingTests.cs` (end of file) | `PostgreSqlKeysetPagingTests` and the `Npgsql.EntityFrameworkCore.PostgreSQL` package reference (csproj and `Directory.Packages.props`) were removed: the 11.0.0-rc.3 release candidate pins `Microsoft.EntityFrameworkCore` to `11.0.0-rc.3.26522.148` exactly, which conflicts with EF Core 11.0.0 (NU1107). | Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 is published: put the class and the package back, and remove this row. |
