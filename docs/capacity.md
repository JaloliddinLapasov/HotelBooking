# Capacity estimate: hotel booking app

These are estimates from assumptions, not measurements. P08 measures the running app.

## Assumptions

| Assumption | Value | Reason |
|---|---:|---|
| Visitors per day | 1,440 | About one visitor a minute |
| Searches per visitor | 20 | Each visitor tries several dates |
| Bookings per day | 20 | Forty rooms, most stays are two nights |
| Peak factor | 10 | Busy minutes compared with the average |
| Rooms | 40 | One availability query per room per search |
| Reservation row size | 600 bytes | One reservation plus its index |
| Search answer size | 2 KB | One search answer as JSON |
| Room photos | 2,000 KB | Ten 200 KB photos on the booking page |
| Seconds per day | 86,400 | 24 × 60 × 60 |

## Results

| Number | Calculation | Result |
|---|---|---:|
| Searches, average | 1,440 × 20 ÷ 86,400 s | 0.33 per second |
| Searches, peak | 0.33 × 10 | 3.33 per second (200 per minute) |
| Database queries, peak | 3.33 × 40 rooms | 133 per second |
| Reservation storage | 20 × 365 × 600 bytes | 4.38 MB per year |
| Bandwidth, peak | 3.33 × 2 KB; 0.17 × 2,000 KB | 6.67 KB/s search answers; 333 KB/s photos |

## P10 notification queue

The notification queue is bounded (default capacity 100) and has one worker. A worker can have one email in flight in addition to the items waiting in the queue. Queue saturation rejects only the email; the already confirmed booking remains accepted. Set `HOTEL_EMAIL_SECONDS=1` to simulate a one-second sender and `HOTEL_NOTIFICATION_QUEUE_CAPACITY` to run a smaller-capacity burst.

`tools\burst.ps1 -Count 30` submits distinct, non-overlapping reservations concurrently and prints the HTTP outcomes plus `/stats` counters. For a stable saturation test, run the app with a small queue and `HOTEL_EMAIL_SECONDS=1`; see [queue-trace.md](queue-trace.md) for the deterministic one-worker trace.

## P08 measured results

- The local 1,000-search run measured 13.742 ms p95 without cache and 5.250 ms with Redis (S1 target ≤ 1 second).
- Reservation-store queries fell from 2,000 to 2 (`GET /stats`): one cache miss for the two seeded rooms, then 999 hits.
- These are sequential local measurements, not a production load test. See [cache-experiment.md](cache-experiment.md) for reproduction details.

## P12 operational footprint

The P12 Compose topology adds a physical PostgreSQL replica, a separate payments database, and a durable Redis Streams broker. These services add independent storage and recovery responsibilities; the estimates above do not include their CPU, network, WAL, or operational overhead. The local three-burst replica replay observation is in [replica-lag.md](replica-lag.md); it is a reproducible smoke measurement, not a capacity guarantee.

The default saga retries persisted incomplete steps and uses idempotent charge/refund IDs. The optional P12b two-phase workflow additionally requires prepared-transaction slots and a recovery worker. See [two-phase-cost.md](two-phase-cost.md) for protocol operation counts rather than unsupported throughput estimates.
