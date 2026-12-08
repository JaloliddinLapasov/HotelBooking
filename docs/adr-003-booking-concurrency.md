# ADR-003: Enforce booking overlap in the database

- **Status:** Accepted
- **Date:** 2026-12-08

## Context

`BookingService` checks availability and then inserts. Two requests can both see an available room before either inserts, so the pre-check alone cannot protect a room across concurrent requests or application instances.

## Options considered

| Strategy | What it protects | Cost and limitation |
|---|---|---|
| In-process lock | Requests entering one process | Easy to add, but a second app process has a different lock; it is not an integrity boundary for PostgreSQL. |
| `SELECT ... FOR UPDATE` guard row | Requests that lock the same existing room row in one transaction | Requires a transaction around check and insert, consistent lock ordering, and holding the lock for the whole booking. A missing/misplaced lock path can still bypass it. |
| Optimistic version check | Writers that update and compare the same version row | Requires retry/conflict handling and a shared guard row; a version check that is not atomic with the overlap insert can still admit overlapping date ranges. |
| PostgreSQL exclusion constraint | Every confirmed insert, regardless of app instance or code path | Requires `btree_gist` and handling SQLSTATE `23P01`; concurrent conflicting inserts are serialized by PostgreSQL. |

## Decision

Use the PostgreSQL exclusion constraint:

```sql
EXCLUDE USING gist (
    room WITH =,
    daterange(check_in, check_out, '[)') WITH &&
)
WHERE (status = 'Confirmed');
```

The half-open range allows a new guest to check in on the prior guest's checkout date. The in-memory store mirrors this with a lock around its final overlap check and insert. The service keeps its initial overlap query for a fast 409, but catches only `OverlapRejectedException` from the final save so the database refusal also becomes 409. IDs come from a PostgreSQL sequence to avoid collisions between separate app instances.

## Consequences

- The database is the final integrity boundary; no application pre-check can bypass the overlap rule.
- The race test sends simultaneous HTTP requests and expects exactly one 201, one 409, and one confirmed row.
- `db/init.sql` installs the extension, constraint, and ID sequence. Existing deployments must apply these schema changes before using the updated app; resolve any pre-existing overlapping confirmed rows first.
