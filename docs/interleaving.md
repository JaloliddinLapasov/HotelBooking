# P09 concurrency experiment

## The failing interleaving

Before the database constraint, two requests can execute:

| Time | Request A | Request B |
|---|---|---|
| 1 | `HasOverlap(R7, Nov 12–14)` → false | |
| 2 | | `HasOverlap(R7, Nov 12–14)` → false |
| 3 | insert R101 | |
| 4 | | insert R102 |
| 5 | 201 Created | 201 Created |

Each check is correct when it runs; the missing guarantee is an atomic check-and-insert across requests.

## Reproduce the fixed HTTP race

Start the database and Redis, then run two copies of the app against the same database and Redis. In two PowerShell terminals:

```powershell
$env:HOTEL_PORT = "5080"
$env:HOTEL_SLOW_STEP = "300"
dotnet run --project HotelBooking\HotelBooking.csproj
```

```powershell
$env:HOTEL_PORT = "5081"
$env:HOTEL_SLOW_STEP = "300"
dotnet run --project HotelBooking\HotelBooking.csproj
```

In another terminal:

```powershell
.\tools\race.ps1 -FirstUrl http://localhost:5080 -SecondUrl http://localhost:5081
```

The harness uses the same room and stay, starts both requests together, prints their responses, and cancels the winning reservation afterward. Expected result: one 201, one 409, and no overlapping confirmed rows. `HOTEL_SLOW_STEP` is a millisecond delay that widens the check-to-save race for this experiment; leave it unset in normal use.

The focused automated API test uses the same interleaving against the thread-safe in-memory store. The PostgreSQL exclusion constraint is the cross-process guarantee.

## Observed run

Two app processes against the same local PostgreSQL database returned one 201 and one 409. The race harness then cancelled the winner; a follow-up overlap query found no remaining confirmed row for the test stay.
