# Samples

## Social

A Native AOT minimal API — accounts, friendships, blocks, notifications, JWT — on the local Xpandables 10.1.0
packages, and its load test. Design: `docs/superpowers/specs/2026-10-06-social-aot-sample-design.md`.

Everything runs in Docker (the SDK image), from the repository root:

| Command | What it does |
|---|---|
| `bash Samples/build/pack.sh` | Packs the libraries into `../Nugets` and clears `Samples/.packages` (run after any library change). |
| `bash Samples/build/test.sh [filter]` | Builds the samples and runs their tests (API tests on a PostgreSQL container). |
| `bash Samples/build/aot.sh` | Publishes the API Native AOT; fails on any trim, AOT or generator warning. |
| `STEPS=100,1000 bash Samples/build/run.sh` | Runs the load test in compose; the report lands in `Samples/reports`. |

`PASSWORD_ITERATIONS` (default 600 000) sets the API's PBKDF2 count: registration and sign-in cost that much CPU each,
which dominates their latency in the report. `API_PORT` (default 8088) is the host port of the API in compose.

The load test fails (exit code 1) on any 5xx, wrong answer or broken invariant; latencies are reported, not gated.
