# Xpandables 10.1.3 Production Hardening — Master Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement each
> workstream plan task-by-task. This file orders the workstreams and holds the release tasks (section I); each
> workstream has its own plan with the tasks.

**Goal:** Fix the fifteen defects and close the production gaps the 2026-11-10 audit found in every library, then
build the 10.1.3 packages locally for the Kamersoft validation.

**Architecture:** Eight workstreams, one branch and one pull request each, merged in dependency order; each is
reviewed task by task, then as a whole branch, and verified in Docker before its merge. A ninth step raises the
version and packs.

**Tech Stack:** .NET 10 (SDK 10.0.403), C# latest, Roslyn incremental generators (netstandard2.0), xUnit,
Testcontainers (SQL Server, PostgreSQL, MySQL, Oracle), Native AOT probes.

**Spec:** `docs/superpowers/specs/2026-11-10-xpandables-10.1.3-production-hardening-design.md`

## Global Constraints

- Warnings are errors; every library builds with 0 warnings.
- Native AOT by generation (no reflection, `JsonTypeInfo` only) except EntityFramework and AspNetCore.Mvc; both AOT
  probes publish clean and exit 0.
- First release: no `[Obsolete]`, no compatibility overloads, no history in docs; a replaced member is removed.
- System.* libraries never reference AspNetCore.*.
- Time from `TimeProvider`, or from the database where the spec says so.
- Tests only in Docker (`.superpowers/sdd/release-1012/*.sh`).
- Every review minor is fixed. Nothing is published; no public deployment without the owner's consent.
- A pull request is merged (master local + remote) only when its workstream is entirely correct: task reviews,
  whole-branch review, full verification green.
- A design doubt is put to the owner before the code is written.

## Workstreams and order

| # | Section | Plan | Branch | Depends on |
|---|---------|------|--------|------------|
| 1 | B — System.Net, Validations, AspNetCore.Net, Mvc | `2026-11-10-1013-b-net-aspnetcore.md` | `feat/1013-b-net-aspnetcore` | — |
| 2 | E — System.Data, EntityFramework | `2026-11-10-1013-e-data.md` | `feat/1013-e-data` | — |
| 3 | A — System.Handlers (CQRS, idempotency) | `2026-11-10-1013-a-handlers.md` | `feat/1013-a-handlers` | B, E |
| 4 | C — System.Rests | `2026-11-10-1013-c-rests.md` | `feat/1013-c-rests` | B |
| 5 | D — AsyncPaged | `2026-11-10-1013-d-asyncpaged.md` | `feat/1013-d-asyncpaged` | E (EF overloads) |
| 6 | F — Events: event store | `2026-11-10-1013-f-event-store.md` | `feat/1013-f-event-store` | E |
| 7 | G — Events: outbox, inbox, delivery | `2026-11-10-1013-g-outbox-inbox.md` | `feat/1013-g-outbox-inbox` | E, F, A |
| 8 | H — Tracing, metrics, correlation | `2026-11-10-1013-h-telemetry.md` | `feat/1013-h-telemetry` | B, F, G |
| 9 | I — Release 10.1.3 | this file | `chore/version-10.1.3` | all |

Workstreams run one at a time (shared files: the generators, the event table scripts, the READMEs). Before a
workstream starts, its plan is re-read against master: names produced by an earlier workstream (the "Consumes"
blocks) are reconciled with what was merged, and the plan is corrected in its first commit when they differ.

## The fifteen defects and where they are fixed

| Defect | Spec | Workstream |
|--------|------|------------|
| All-streams subscription and global read skip events | F1 | F |
| `IAuthorizedRequest` without effect by default | A1 | A |
| Outbox reorders events of one aggregate | G1 | G |
| Outbox/inbox grow without bound; parked rows unrecoverable | G3, G4 | G |
| Delete and truncate corrupt streams | F3 | F |
| Documented bus setup breaks appends | G5 | G |
| SQLite reuses sequence numbers | F6 | F |
| Cursor paging repeats the same page | D1, D2 | D |
| REST path values not validated | C1 | C |
| REST writes sent with a bare `Authorization: Bearer` | C2 | C |
| Retried stream uploads always fail | C4 | C |
| Large `Contains` lists fail on SQL Server | E1 | E |
| `DateOnly`/`TimeOnly` parameters unmapped | E2 | E |
| `Result` hides failures and misreports errors | B1, B2, B4 | B |
| No maximum page size | D3 | D |

## Section I — Release 10.1.3

Branch: `chore/version-10.1.3`, after workstream H is merged.

### Task I.1: Version and documents

**Files:**
- Modify: `Directory.Build.props` (`<Version>`), `CHANGELOG.md` (lines 1 and 3), `System.Generators/README.md`
  (the `PackageReference` sample), `Samples/Directory.Packages.props` (the three `Xpandables.*` versions),
  `Samples/README.md:5`, `Samples/docs/api-web.md:1`, `Samples/Social.Api.Tests/PackageConsumptionTests.cs`
  (the summary and `new Version(10, 1, 2, 0)`)

- [ ] **Step 1: Set 10.1.3**

```bash
sed -i 's#<Version>10.1.2</Version>#<Version>10.1.3</Version>#' Directory.Build.props
sed -i '1s/v10.1.2/v10.1.3/; 3s/version 10.1.2/version 10.1.3/' CHANGELOG.md
sed -i 's/Version="10.1.2" PrivateAssets/Version="10.1.3" PrivateAssets/' System.Generators/README.md
sed -i '/Xpandables\./s/Version="10.1.2"/Version="10.1.3"/' Samples/Directory.Packages.props
sed -i '5s/Xpandables 10.1.2/Xpandables 10.1.3/' Samples/README.md
sed -i '1s/Xpandables 10.1.2/Xpandables 10.1.3/' Samples/docs/api-web.md
sed -i 's/packed 10.1.2 libraries/packed 10.1.3 libraries/; s/new Version(10, 1, 2, 0)/new Version(10, 1, 3, 0)/' Samples/Social.Api.Tests/PackageConsumptionTests.cs
grep -rn "10\.1\.2" --include=*.md --include=*.props --include=*.csproj --include=*.cs . | grep -v "docs/superpowers\|\.superpowers\|/obj/\|/bin/\|Samples/.packages\|Samples/docs/api-rests.md"
```

Expected: the last command prints nothing.

- [ ] **Step 2: CHANGELOG read-through**

Read `CHANGELOG.md` whole. Every package paragraph describes what the package provides now, including what
workstreams A–H added (each workstream's last task added its sentences); nothing describes a change from an
earlier version. Fix any sentence that does.

- [ ] **Step 3: Commit**

```bash
git add Directory.Build.props CHANGELOG.md System.Generators/README.md Samples
git commit -m "Version 10.1.3"
```

### Task I.2: Full verification

- [ ] **Step 1: Every library and unit test project**

```bash
LIBS="$(git ls-files '*.csproj' | grep -vE 'Tests|Benchmarks|AotProbe|Samples' | tr '\n' ' ')" TESTS="$(git ls-files '*Tests.csproj' | grep -vE 'IntegrationTests|Samples' | tr '\n' ' ')" bash .superpowers/sdd/release-1012/green.sh
```

Expected: 13 lines `0 Warning(s)  0 Error(s)`, every test project `Passed!`.

- [ ] **Step 2: Integration suites and AOT**

```bash
P=System.Data.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
P=System.Events.IntegrationTests bash .superpowers/sdd/release-1012/integration.sh
bash .superpowers/sdd/release-1012/aot.sh
```

Expected: both `Passed!`; both probes publish without warning and print `EXIT 0`.

- [ ] **Step 3: Pull request** — title `Version 10.1.3`, body listing the counts of Steps 1–2. Merged by the
  controller.

### Task I.3: Local packages, Samples, Kamersoft checklist

- [ ] **Step 1: Pack** — `bash .superpowers/sdd/release-1012/pack.sh`. Expected: 12 `.nupkg` and 11 `.snupkg`, all
  `10.1.3`, in `C:\Users\Kamersoft\Software\Nugets`; `unzip -l …/Xpandables.Generators.10.1.3.nupkg | grep
  analyzers/dotnet/cs` shows the two analyzer DLLs.

- [ ] **Step 2: Samples on the packages** — run `Samples/Social.Api.Tests` (with the Docker socket, as
  `integration.sh` does, the Nugets folder mounted at `/Nugets`) and `Samples/Social.LoadTest.Tests`. Expected:
  both `Passed!`.

- [ ] **Step 3: Kamersoft checklist** — give the owner one list of the behavioural changes to apply, built from
  the "Migration notes for the checklist" section that each workstream's final report carries (handler
  registration without flags, pipeline order, `Result` null/merge/status changes, exception statuses, REST security
  and path validation, cursor tokens and page-size limits, connection release mode, unordered paging refused,
  event table scripts to re-create, subscriptions named, bus registration, correlation header).

- [ ] **Step 4: Wait for the owner's validation.** Nothing is published. A defect found in Kamersoft goes into a
  fix branch and the version is raised for the next local round.
