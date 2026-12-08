# Hotel booking · P09 (C#)

The P04 booking rules now live behind four P06 module boundaries: Rooms, Reservations, Payments, and Notifications. P07 exposes the booking flow as an ASP.NET Core API backed by PostgreSQL.

Requires the .NET 10 SDK and Docker Desktop.

```powershell
dotnet test HotelBooking.Tests\HotelBooking.Tests.csproj
docker compose up -d
dotnet run --project HotelBooking\HotelBooking.csproj
```

Compose starts PostgreSQL 18 and Redis 7. The API listens on `http://localhost:5080`; its contract is at `http://localhost:5080/openapi.yaml`.

| Method and path | Purpose |
|---|---|
| `GET /rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14` | Search free rooms; optional `limit` (1–100, default 20) and `after` cursor |
| `POST /reservations` | Book a room with JSON `guestName`, `guestEmail`, `room`, `checkIn`, and `checkOut` |
| `DELETE /reservations/{id}` | Cancel a confirmed reservation |
| `GET /stats` | Read process-local search, database-query, cache-hit, and cache-miss counters |

Errors use `application/problem+json` with stable `title`, HTTP `status`, and human-readable `detail` fields.
Availability results use a 30-second Redis cache; successful bookings and cancellations advance its version. PostgreSQL remains the source of truth and rejects overlapping confirmed stays with an exclusion constraint.

The P04 console examples remain available:

```powershell
dotnet run --project HotelBooking\HotelBooking.csproj -- --demo
dotnet run --project HotelBooking\HotelBooking.csproj -- --race
```

`--race` demonstrates the P04 interleaving against the thread-safe in-memory store. For the PostgreSQL race across two app processes, follow [docs/interleaving.md](docs/interleaving.md) and run `tools\race.ps1`. PostgreSQL data survives container restarts in the `hotel-data` volume. Set `HOTEL_DB_PORT` if local port 5432 is already in use, and set the same variable before running the app. Set `HOTEL_REDIS_CONNECTION` if Redis is not on `localhost:6379`.

Run `tools\measure.ps1` for the 1,000-search timing and `/stats` experiment; use `-CheckIn` and `-CheckOut` to test another stay. Assumptions and measured results are in [docs/capacity.md](docs/capacity.md) and [docs/cache-experiment.md](docs/cache-experiment.md). Decisions are in [docs/adr-001-modular-monolith.md](docs/adr-001-modular-monolith.md), [docs/adr-002-cache-availability.md](docs/adr-002-cache-availability.md), and [docs/adr-003-booking-concurrency.md](docs/adr-003-booking-concurrency.md).
