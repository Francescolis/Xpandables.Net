# Samples

## Social

A Native AOT minimal API — accounts, friendships, blocks, notifications, JWT — on the local Xpandables 11.0.0
packages, and its load test. Design: `docs/superpowers/specs/2026-10-06-social-aot-sample-design.md`.

Everything runs in Docker (the SDK image), from the repository root:

| Command | What it does |
|---|---|
| `bash Samples/build/pack.sh` | Packs the libraries into `../Nugets` and clears `Samples/.packages` (run after any library change). |
| `bash Samples/build/test.sh [filter]` | Builds the samples and runs their tests (API tests on a PostgreSQL container). |
| `bash Samples/build/aot.sh` | Publishes the API Native AOT; fails on any trim, AOT or generator warning. |
| `STEPS=100,1000 bash Samples/build/run.sh` | Runs the load test in compose; the report lands in `Samples/reports`. |

`API_PORT` (default 8088) is the host port of the API in compose.

The load test fails (exit code 1) on any 5xx, wrong answer or broken invariant; latencies are reported, not gated.

## Marketplace (sagas)

`Marketplace.Api` is a Native AOT minimal API whose orders are orchestrated by Xpandables.Sagas over PostgreSQL: payment
(retried while the issuer is flaky, refunded on a later failure), stock (released), delivery (the pivot). The
participants are in-process inbox consumers that answer according to the order's scenario, after a random latency. It
exports its traces and metrics with OpenTelemetry (OTLP) and maps the operations endpoints (`/_ops/sagas`,
`/_ops/events`) behind an `X-Ops-Key` header.

| Endpoint | |
|---|---|
| `POST /orders` `{"total": 42, "scenario": "Succeeds"}` | Places an order (scenarios: `Succeeds`, `PaymentDeclined`, `PaymentFlaky`, `OutOfStock`, `DeliveryRejected`) |
| `GET /orders/{orderId}` | The order's saga id |
| `POST /demo/load?orders=500` | Places orders with every outcome, to feed the dashboards |

## Observability

`observability/` is the reference monitoring stack of Xpandables.Events and Xpandables.Sagas, fed by the Marketplace
sample: Prometheus 3 receiving OTLP (`--web.enable-otlp-receiver`), Grafana with the *Xpandables Sagas* and *Xpandables
Events* dashboards and their data sources provisioned, the alert rules (`prometheus/xpandables-alerts.yml`), and the
Aspire dashboard for traces. From the repository root, after `bash Samples/build/pack.sh`:

```bash
docker compose -f Samples/observability/docker-compose.yml up --build -d
curl -X POST "http://localhost:8090/demo/load?orders=500"
```

Grafana: http://localhost:3000 · Prometheus: http://localhost:9090 (alerts: `/alerts`) · Aspire: http://localhost:18888 ·
operations: `curl -H "X-Ops-Key: local-ops-key" http://localhost:8090/_ops/sagas/counts`.

The dashboards and the rules query only metrics the libraries emit: `System.Sagas.Tests` (`ObservabilityTests`) checks
every name against the instruments of both meters, after Prometheus's OTLP name translation. Another monitoring backend
needs its own dashboards (the instrument names and tags are in the Xpandables.Events and Xpandables.Sagas READMEs).
