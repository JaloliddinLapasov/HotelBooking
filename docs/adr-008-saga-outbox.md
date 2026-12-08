# ADR-008: Use a booking saga and transactional outbox

- **Status:** Accepted
- **Date:** 2026-12-08

## Context

The card company does not share the hotel database transaction boundary. Email delivery also cannot be committed atomically with a reservation. The hotel must survive process failure between those operations without losing a successful charge, double-booking a held room, or losing a confirmation event.

## Decision

Use the persisted booking saga as the default workflow. Create a `Pending` reservation hold, issue idempotent charge/refund requests, recheck room service in the confirmation transaction, and persist the outbox event with confirmation. A recovery worker advances incomplete saga states. The outbox relay publishes before marking sent; the consumer deduplicates by note ID and acknowledges after its email-log transaction commits.

## Consequences

- Each database commits locally; intermediate states are visible and recoverable rather than hidden behind distributed locks.
- A room withdrawn after charge requires compensation. A card company that refuses a refund leaves a visible `stuck` saga for operational handling.
- Redis Stream delivery is at least once. The durable email log prevents duplicate local handling but cannot promise exactly-once delivery by a third-party mail provider.
- P12b's 2PC coordinator remains selectable for comparison with `HOTEL_BOOKING_WORKFLOW=two-phase`.
