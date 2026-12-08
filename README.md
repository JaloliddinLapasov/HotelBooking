# Hotel booking · P12 (C#)

The P04 booking rules now live behind four P06 module boundaries: Rooms, Reservations, Payments, and Notifications. P07 exposes the booking flow as an ASP.NET Core API backed by PostgreSQL.

Requires the .NET 10 SDK and Docker Desktop.

```powershell
dotnet test HotelBooking.Tests\HotelBooking.Tests.csproj
docker compose up -d
dotnet run --project HotelBooking\HotelBooking.csproj
```

Compose starts PostgreSQL 18 for the hotel and payments databases, an asynchronous physical replica, Redis 7 for availability caching, and Redis 8 for the durable stream broker. The API listens on `http://localhost:5080`; its contract is at `http://localhost:5080/openapi.yaml`.

| Method and path | Purpose |
|---|---|
| `GET /rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14` | Search free rooms; optional `limit` (1–100, default 20) and `after` cursor |
| `POST /reservations` | Book a room with JSON `guestName`, `guestEmail`, `room`, `checkIn`, and `checkOut` |
| `GET /reservations/{id}` | Read reservation details from the replica, or from the primary during the five-second read-your-writes window |
| `PUT /reservations/{id}/special-request` | Store special-request text with its version vector; stale/concurrent updates return 409 |
| `DELETE /reservations/{id}` | Cancel a confirmed reservation |
| `GET /stats` | Read process-local search, cache, and notification-queue counters |

Errors use `application/problem+json` with stable `title`, HTTP `status`, and human-readable `detail` fields.
Availability results use a 30-second Redis cache; successful bookings and cancellations advance its version. PostgreSQL remains the source of truth and rejects overlapping active stays with an exclusion constraint.
Reservation requests may include an `Idempotency-Key` header (up to 200 characters). Retrying the same key and request replays the original booking; reusing the key with a different request returns 422. Confirmation emails are placed in a bounded in-process queue so delivery does not hold up the booking response. Set `HOTEL_EMAIL_SECONDS` to simulate delivery delay and `HOTEL_NOTIFICATION_QUEUE_CAPACITY` to configure the queue (default 100). A full queue rejects the confirmation, not the booking; `/stats` reports accepted, rejected, completed, and currently queued notifications.

Compose runs the PostgreSQL primary on port 5432, its streaming read replica on 5433, the separate payments database on 5434, the Redis availability cache on 6379, and the durable Redis Streams broker on 6380. Reservation reads and availability cache misses use the replica by default, falling back to primary if the replica is unavailable. A successful write sets the HttpOnly `hotel-wrote-at` cookie; reads from that client use the primary for five seconds by default. Set `HOTEL_READ_YOUR_WRITES_SECONDS` to change the window. Database-backed responses include the `hotel-read-from` header; Redis cache hits do not.

The default booking workflow is a persisted saga: it reserves inventory, charges the separate payments owner, checks that the room remains in service, then confirms and writes an outbox event. Recovery workers retry incomplete work; a failed room check is compensated with an idempotent refund. Set `HOTEL_BOOKING_WORKFLOW=two-phase` to exercise P12b's prepared-transaction coordinator instead. `HOTEL_NODE_ID` selects the local version-vector counter name for special-request updates.

Run the measured P12 reports and architecture decisions in [docs/two-databases.md](docs/two-databases.md), [docs/two-phase-cost.md](docs/two-phase-cost.md), [docs/outbox-trace.md](docs/outbox-trace.md), [docs/saga-trace.md](docs/saga-trace.md), and [docs/clash-report.md](docs/clash-report.md). The P12 ADRs are [ADR-007](docs/adr-007-two-phase-commit.md) and [ADR-008](docs/adr-008-saga-outbox.md).

For existing PostgreSQL volumes, apply the additive hotel and payments schemas before deploying: `Get-Content -Raw db\init.sql | docker compose exec -T db psql -v ON_ERROR_STOP=1 -U hotel -d hotel -f -` and `Get-Content -Raw db\payments.sql | docker compose exec -T payments psql -v ON_ERROR_STOP=1 -U hotel -d payments -f -`. These scripts are safe to rerun and do not recreate or clear persistent data volumes. Compose initialization scripts otherwise run only for a new volume.

The P04 console examples remain available:

```powershell
dotnet run --project HotelBooking\HotelBooking.csproj -- --demo
dotnet run --project HotelBooking\HotelBooking.csproj -- --race
```

`--race` demonstrates the P04 interleaving against the thread-safe in-memory store. For the PostgreSQL race across two app processes, follow [docs/interleaving.md](docs/interleaving.md) and run `tools\race.ps1`. PostgreSQL data survives container restarts in the `hotel-data` volume. Set `HOTEL_DB_PORT` if local port 5432 is already in use, and set the same variable before running the app. Set `HOTEL_REDIS_CONNECTION` if Redis is not on `localhost:6379`.

Run `tools\measure.ps1` for the 1,000-search timing and `/stats` experiment; use `-CheckIn` and `-CheckOut` to test another stay. Assumptions and measured results are in [docs/capacity.md](docs/capacity.md), [docs/cache-experiment.md](docs/cache-experiment.md), and [docs/replica-lag.md](docs/replica-lag.md). Decisions are in [docs/adr-001-modular-monolith.md](docs/adr-001-modular-monolith.md), [docs/adr-002-cache-availability.md](docs/adr-002-cache-availability.md), and [docs/adr-003-booking-concurrency.md](docs/adr-003-booking-concurrency.md).
Run `tools\burst.ps1` to submit parallel bookings and inspect notification backpressure. Queue behavior and shutdown guarantees are recorded in [docs/queue-trace.md](docs/queue-trace.md), [docs/adr-004-notification-concurrency.md](docs/adr-004-notification-concurrency.md), and [docs/adr-005-idempotent-booking.md](docs/adr-005-idempotent-booking.md).
