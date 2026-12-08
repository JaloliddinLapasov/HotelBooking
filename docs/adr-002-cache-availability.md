# ADR-002: Cache availability results

- **Status:** Accepted
- **Date:** 2026-12-08

## Context

Availability search repeatedly asks whether each room overlaps a stay. P07 estimates 133 room checks per second at peak, and each response is independent of the guest. Booking correctness cannot depend on a cached answer.

## Decision

Cache the complete free-room list in Redis using `availability:{version}:{checkIn}:{checkOut}` with a 30-second TTL. Apply cursor pagination after the cache lookup. A cache miss reads PostgreSQL; booking and cancellation always use PostgreSQL. Every accepted reservation and successful cancellation increments the shared `availability:version`, so subsequent requests use a new key. A fill that finishes late is written under the version captured at lookup and cannot populate the new version.

The API counts searches, reservation-store calls, cache hits, and misses in process-local `/stats`. The measurement procedure and actual run are recorded in [cache-experiment.md](cache-experiment.md).

## Consequences

- Repeated searches for the same stay avoid reservation-store overlap calls until expiry or a reservation change.
- A booking never trusts Redis and still returns 409 when PostgreSQL reports a conflict.
- Availability can be stale for up to 30 seconds if a reservation change is made outside this application; in-app successful mutations invalidate immediately.
- Redis availability is required by default. `HOTEL_AVAILABILITY_CACHE_ENABLED=false` is a measurement switch for the uncached baseline, not a production fallback.
- All app processes must use the same Redis database and version key.
