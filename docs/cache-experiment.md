# P08 cache experiment

## Reproduce

Run `docker compose up -d` and start the app. `GET /stats` reports counters since that app process started. Run the measurement tool from the repository root:

```powershell
.\tools\measure.ps1
```

For an uncached baseline, stop the app, set `HOTEL_AVAILABILITY_CACHE_ENABLED=false`, restart it, and run the tool. For the cached run, restart without that variable, clear only the dedicated local Redis cache, and run the same 1,000 requests:

```powershell
docker compose exec -T redis redis-cli FLUSHDB
.\tools\measure.ps1
```

Use a dedicated development Redis database before `FLUSHDB`; it removes every key in the selected database. The tool reports average and p95 request time plus the `/stats` counter deltas. The query counter wraps the reservation-store contract, so an uncached search over the two seeded rooms adds two database queries.

The tool accepts `-CheckIn` and `-CheckOut` for another stay. To exercise one hot key, run the same dates for every request, for example `.\tools\measure.ps1 -CheckIn 2026-12-31 -CheckOut 2027-01-02`. Concurrent guests searching that stay share the Redis key; availability reads move off PostgreSQL after the first miss, while booking writes and conflict checks remain in PostgreSQL.

## Results

Measurements are from the local .NET 10 app and Docker PostgreSQL/Redis setup. They are environment-specific, not a production load test.

| Run | Searches | Average | p95 | Database queries | Cache hits | Cache misses |
|---|---:|---:|---:|---:|---:|---:|
| No cache | 1,000 | 13.227 ms | 13.742 ms | 2,000 | 0 | 0 |
| Redis cache, 30-second TTL | 1,000 | 6.160 ms | 5.250 ms | 2 | 999 | 1 |
| Same Redis hot key (31 Dec–2 Jan) | 1,000 | 4.993 ms | 8.035 ms | 2 | 999 | 1 |

The cached run reduced average latency by about 53% and p95 by about 62% in this local sequential run. Reservation-store calls fell by 99.9%; the single cache miss checked both seeded rooms. Both p95 values are below the 1-second S1 target. The cache run includes the first Redis miss; later search requests were hits.

The hot-key run used one stay for all requests, as peak traffic often does. PostgreSQL handled the first miss only; the repeated reads went to Redis. This shifts repeated-search work away from PostgreSQL, but Redis and its shared key become the next capacity dependency.

## Stale-result check

1. Search for 12–14 November and note that R7 is free.
2. Book R7 for those dates.
3. Search again; R7 is absent because the successful POST advanced `availability:version`.
4. Attempt an overlapping booking; it still checks PostgreSQL and returns 409.
5. Cancel the reservation and search again; R7 is free after the successful DELETE advances the version.

The cache is an optimization for availability reads only. Booking never reads cached availability.
