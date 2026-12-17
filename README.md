# Distributed order processing

A small inventory-order workflow exploring a common failure mode in distributed applications: the database commit succeeds, but publishing the corresponding message fails. This is a standalone portfolio project using fictional products.

## Local setup

Requires Docker Compose. Copy `.env.example` to `.env`, replace the sample passwords with URL-safe random values, then run:

```sh
docker compose up --build
```

Submit a demo order:

```sh
curl -i -X POST http://localhost:8080/orders \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: example-001' \
  -d '{"sku":"PAPER-A4","quantity":10}'
```

Use the returned `Location` header to read its status. Repeating the exact request should return the original order; using the same key with a different quantity should return 409.

## Architecture

```mermaid
flowchart LR
    C[Client] --> A[Order API]
    A --> P[(PostgreSQL)]
    P --> O[Outbox publisher]
    O --> Q[RabbitMQ]
    Q --> W[Worker]
    W --> P
    A --> R[(Redis)]
```

The API writes the order and outbox row in one transaction. The publisher locks an unpublished row, publishes a persistent message, waits for broker confirmation, then marks the row published. A crash between confirmation and the database commit can result in duplicate delivery. The consumer handles that by applying a conditional update to a terminal state, then acknowledging the message. Redis caches only immutable processed orders; the database is authoritative.

The worker polls the queue for readability and simplicity. This is at-least-once delivery, not exactly-once delivery. Invalid JSON is routed to a dead-letter queue. Transient infrastructure errors close the connection and retry; a pending message is redelivered. There is no durable external side effect or cross-service payment flow in this example.

## Test checklist

`dotnet test tests/Orders.Tests/Orders.Tests.csproj` runs input validation tests. For integration testing, stop the worker, submit an order and verify the accepted state; restart the worker and verify it becomes processed. Repeat with RabbitMQ stopped to exercise the outbox. The unit tests are not a substitute for these integration checks.

The Compose deployment is local only. The API has no authentication. Before a production rollout add identity, authorization, rate limits, schema migrations, durable retry limits, monitoring, secure secrets and database backups. CI runs the unit tests on .NET 8.

> AI-assisted learning project. Source and validation notes are being added; not an independently verified production deployment.
