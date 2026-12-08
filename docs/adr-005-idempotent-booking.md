# ADR-005: Make reservation retries idempotent

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

A client can lose a successful `201 Created` response and retry `POST /reservations`. Without an idempotency key, the retry may create a second reservation or fail because the first booking now overlaps.

## Decision

`POST /reservations` accepts an optional `Idempotency-Key` header. When supplied, the API hashes the normalized guest, room, and stay fields with SHA-256. It inserts the key and hash, saves the reservation, and stores its reservation ID in one PostgreSQL transaction. Notifications are queued only after commit.

A repeated key with the same hash returns the original `201` response and reservation ID without booking or queuing again. A repeated key with a different hash returns `422 IdempotencyKeyReused`. The unique-key violation is the race signal: the failed transaction is rolled back before the existing row is read. Only PostgreSQL unique violation `23505` for `idempotency_keys_pkey` is treated as a replay; other database failures remain errors. Failed/unavailable bookings roll back the key claim so a later valid attempt can use it.

`SafeRetryPolicy` bounds retries to five attempts and an overall deadline, with capped exponential full jitter. Callers must reuse the same idempotency key and retry only explicitly classified transient results or exceptions.

## Consequences

- The idempotency row and reservation either commit together or do not exist; a retry cannot create a second reservation.
- `db/init.sql` creates the table for new databases. Existing persistent databases must apply the `idempotency_keys` table statement before deploying the key-aware API.
- Keys are retained in PostgreSQL; retention/cleanup must not remove keys while clients may still retry them.
- This protects booking creation, not the durability of the in-memory notification queue. See [adr-004-notification-concurrency.md](adr-004-notification-concurrency.md).
