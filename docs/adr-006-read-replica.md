# ADR-006: Serve reservation reads from an asynchronous replica

- **Status:** Accepted
- **Date:** 2026-12-08

## Context

Reservation and availability reads are currently served from the primary even though they do not modify data. An asynchronous physical replica can take that read load, but replication delay can make a newly created or cancelled reservation temporarily appear stale.

## Decision

PostgreSQL streams WAL asynchronously to a physical read replica. Reservation reads and availability cache misses use the replica by default. If a replica read fails, the API logs the failure and retries that read on the primary. Database-backed responses report their source in the `hotel-read-from` response header; an availability cache hit has no such header.

A successful booking or cancellation sets an HttpOnly, same-site `hotel-wrote-at` cookie containing the write timestamp. Reads from that client use the primary for five seconds by default; `HOTEL_READ_YOUR_WRITES_SECONDS` configures the window. The API accepts only timestamps between the current time and the configured cutoff.

Writes remain on the primary. Replica replay lag is measured with `tools\replica-lag.ps1`; the local result is recorded in [replica-lag.md](replica-lag.md).

## Consequences

- Reads are distributed without weakening the primary's booking-integrity constraints.
- A client's immediate follow-up read is read-your-writes consistent for the configured window. After that window, it may observe normal asynchronous-replication delay.
- The `hotel-read-from` header makes routing observable, and `Cache-Control: no-store` prevents caching a response across the two sources.
