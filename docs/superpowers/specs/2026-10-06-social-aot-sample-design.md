# Social: a Native AOT sample API and its load test

## Purpose

Validate the Xpandables 10.1.0 packages the way a consumer receives them, in a real ASP.NET Core minimal API published
Native AOT, then under load up to 10 000 simultaneous users. Success is correctness under load (no unexpected error, no
wrong answer, no broken invariant); latency and throughput are measured and reported, and become gates once a baseline
exists.

## Decisions (owner, 2026-10-06)

- Lives in this repository, under `Samples/`, outside `Xpandables.Net.slnx`; references the local 10.1.0 packages
  (`C:\Users\Kamersoft\Software\Nugets`), not the library projects, so packaging and generator delivery are tested.
- Friendship = request then accept or decline; no request while the reverse one is pending; directional blocks.
- Event sourcing for the aggregates, read tables for queries, notifications through integration events.
- Load profile in steps (100, 1 000, 5 000, 10 000 users), correctness as the gate, latency report-only at first.
- `TextCryptography.HashPassword` takes its iteration count (library change, its own PR: `feat/password-iterations`).

## Projects

| Project | Role |
|---|---|
| `Samples/Social.Contracts` | Requests, responses and notifications shared by the API and the load client; one source-generated `JsonSerializerContext`. |
| `Samples/Social.Api` | Minimal API, `PublishAot=true`, linux-x64. Zero trim (IL2xxx), AOT (IL3xxx) and generator warnings. |
| `Samples/Social.Api.Tests` | Unit tests of the domain rules (aggregates, validators). |
| `Samples/Social.LoadTest` | Console load client: drives the API through System.Rests requests, verifies invariants, writes the report. |

`Samples/nuget.config` adds the local package folder; `Samples/Directory.Packages.props` pins the Xpandables packages to
10.1.0. `Samples/docker-compose.yml` runs PostgreSQL 17, the API (a `runtime-deps` image holding the AOT binary) and the
load client; `docker compose up --abort-on-container-exit --exit-code-from loadtest` is the whole run.

Libraries exercised: Xpandables.Net (Result, Optional, ElementCollection, TextCryptography, correlation context,
MemoryAwareCache), Validations (generated validators), Handlers (mediator, Validation and DataUnitOfWork behaviors),
Events (aggregates, event store, snapshots, outbox, scheduler, inbox), Data (PostgreSQL, compiled queries,
repositories), AsyncPaged and AspNetCore.AsyncPaged (streamed paged lists), AspNetCore.Net (generated routes, filters,
problem details), Rests (load client), Generators (all of the above). Not exercised: AspNetCore.Mvc and EntityFramework,
which are not AOT compatible.

## Domain

### Aggregates (System.Events)

- **`UserAccount`**, one stream per user: `AccountRegistered(Name, BirthDate, Email, PasswordHash)`, `AccountDeleted`.
- **`Friendship`**, one stream per pair of users. The stream id is a name-based GUID (RFC 9562 v5) of the two account
  ids in ascending order, so A–B and B–A are the same stream. It derives from `AggregateStateContext<FriendshipState>`:
  states `None`, `Requested(by)`, `Friends`; blocks are a set of directed pairs kept beside the state. Events:
  `FriendRequested`, `FriendRequestAccepted`, `FriendRequestDeclined`, `FriendRequestCancelled`, `FriendshipEnded`,
  `UserBlocked`, `UserUnblocked`. Snapshots every 50 events.

Concurrency: the event store's expected version. A concurrent append on the same stream fails; the API answers 409 with
`Retry-After: 0` and a `retryable` extension; the client retries.

### Rules

| Action | Outcome |
|---|---|
| A requests B | 409 when A→B is pending, B→A is pending (accept it instead), A and B are friends, or A blocked B. 404 when B blocked A (B does not exist for A). Otherwise pending A→B; B is notified. |
| B accepts / declines | Only the recipient of a pending request; accept makes them friends and notifies A; decline notifies no one. |
| A cancels | Only the sender of a pending request. |
| End friendship | Either party; both are notified. 409 when not friends. |
| A blocks B | Ends a friendship or a pending request. If they were friends, both get "friendship ended" (the block is not revealed). B no longer sees A (`/users`, `/users/{id}`) and cannot request A. 409 when already blocked. |
| A unblocks B | 409 when not blocked. |
| Delete account | Every friendship and pending request of the account ends; each former friend is notified ("account deleted"); its blocks are removed; it disappears from every list; its tokens get 401 from the next request. |
| Register | Name 1–100 characters; valid email, unique (case-insensitive); age ≥ 18 by the API's `TimeProvider`; password ≥ 8 characters. 400 with field errors, 409 when the email is taken. |

### Read tables (System.Data, PostgreSQL)

`users(id, name, email unique lower-cased, birth_date, password_hash, registered_on)`,
`friendships(user_low, user_high, status, requested_by, updated_on)`, `blocks(blocker, blocked)`,
`notifications(id, user_id, kind, other_user_id, other_user_name, occurred_on, read_on)`. Domain event consumers update
them in the append's transaction, so the email uniqueness is enforced by the unique index at registration. The event
store, outbox and inbox tables come from the System.Events PostgreSQL scripts.

### Notifications

Integration events `FriendRequestReceived`, `FriendRequestAccepted`, `FriendshipEnded`, `FriendAccountDeleted`, one per
recipient, queued by the domain consumers (outbox, same transaction), published by the hosted scheduler to the
in-process bus, consumed through the inbox (idempotent) into `notifications`.

## API

Routes are `IMinimalEndpointRoute` types registered by the generator; each sends one mediator request.

| Method | Route | Auth |
|---|---|---|
| POST | `/accounts` → 201 + Location | public |
| POST | `/auth/token` (email, password) → `{ accessToken, expiresAt }` | public |
| GET, DELETE | `/me` | JWT |
| GET | `/users?pageSize&after` — users who did not block me, me and deleted accounts excluded; streamed pages (AsyncPaged) | JWT |
| GET | `/users/{id}` (404 when that user blocked me) | JWT |
| POST, DELETE | `/users/{id}/friend-request` (send, cancel) | JWT |
| POST | `/users/{id}/friend-request/accept`, `/users/{id}/friend-request/decline` | JWT |
| DELETE | `/users/{id}/friendship` | JWT |
| PUT, DELETE | `/users/{id}/block` | JWT |
| GET | `/me/friends`, `/me/friend-requests` (`incoming`, `outgoing`) — paged | JWT |
| GET | `/me/notifications?after` — paged; POST `/me/notifications/read` | JWT |
| GET | `/health` (database, scheduler health check) | public |

**JWT:** HS256, key and issuer from configuration, 1 hour, `sub` = account id. Issued with `JsonWebTokenHandler`,
validated by `Microsoft.AspNetCore.Authentication.JwtBearer`. A deleted account's id is added to an in-memory set when
`AccountDeleted` is applied; the token validation refuses it. Single instance only: several instances would check the
`users` table instead.

**Passwords:** `TextCryptography.HashPassword(password, iterations)` with `Security:PasswordIterations` (default
`DefaultPasswordIterations`, 600 000). Hashing and verification run behind a semaphore of `Environment.ProcessorCount`
so they do not starve the other endpoints; the report shows their cost apart.

**Errors:** problem details for every failure (Result and the result middleware): 400 validation, 401, 404, 409 (rule,
email taken, concurrency with `retryable`), 500 never expected. `X-Correlation-Id` flows from the client to the events
and notifications.

## Load test

**Journey of a virtual user** (seeded random, reproducible): register, get a token; request about 5 registered users;
accept about 80 % of incoming requests, decline the others; read 2 pages of `/users` and its notifications; about 10 %
end a friendship, about 5 % block someone, about 2 % delete their account at the end. Concurrency 409s are retried (at
most 5 times); rule 409s are counted as expected.

**Steps:** 100, 1 000, 5 000, 10 000 simultaneous users, each step on an emptied database.

**Verification after each step**, once the outbox is drained (60 s at most):
- friendships are symmetric; no pair has pending requests both ways;
- a blocker is invisible to the blocked user in `/users` and `/users/{id}`;
- every friendship end and account deletion the client saw succeed produced its notifications at every party, none
  twice;
- a deleted account appears nowhere and its token gets 401.
The client checks invariants and what it saw succeed, not an exact final state: concurrent actions have no fixed order.

**Report** (console and `Samples/reports/<run>.md`): per step, requests per second; p50, p95, p99 per endpoint; errors by
status; retried conflicts; notification delivery delay p50/p95; API memory and CPU (`docker stats`).

**Exit code:** non-zero on any 5xx, wrong answer or broken invariant. Latency thresholds are reported, not gated, until
the owner sets them from a baseline.

## Testing the sample

Domain rules (both aggregates, the validators, the age rule with a fake `TimeProvider`) are unit tested test-first in
`Social.Api.Tests`. The AOT publication with zero warnings is a gate. The load test is the end-to-end test.

## Out of scope

Several API instances, refresh tokens, email confirmation, real-time push (SSE/WebSocket), a UI.
