# P10 queue trace

## Configuration and latency

`HOTEL_EMAIL_SECONDS=1` makes the simulated synchronous email sender spend one second in `SendConfirmation`. The `Synchronous_email_delay_is_part_of_the_booking_call` test measures that baseline and requires at least 900 ms for a one-second setting. With the bounded sender, the booking call only attempts a non-blocking queue write; the queue test keeps the worker blocked in delivery and verifies that the booking still returns `Accepted`.

## Deterministic saturation trace

The queue test uses capacity 1 and one worker:

| Event | Worker | Waiting queue | Accepted | Rejected | Completed |
|---|---|---|---:|---:|---:|
| Send confirmation R100 | Delivers R100 (blocked) | empty | 1 | 0 | 0 |
| Send confirmation R101 | Delivers R100 (blocked) | R101 | 2 | 0 | 0 |
| Book a third reservation | Delivers R100 (blocked) | R101 | 2 | 1 | 0 |
| Begin graceful shutdown | Drains R100 then R101 | R101, then empty | 2 | 1 | 0, then 2 |

The third reservation is still saved and returns `Accepted`; only its email is rejected. The test verifies the final counters are 2 accepted, 1 rejected, 2 completed, and 0 queued.

## Burst experiment

Run the API with a small queue and slow sender, then submit distinct non-overlapping reservations:

```powershell
$env:HOTEL_EMAIL_SECONDS = '1'
$env:HOTEL_NOTIFICATION_QUEUE_CAPACITY = '4'
dotnet run --project HotelBooking\HotelBooking.csproj
```

In another PowerShell window:

```powershell
.\tools\burst.ps1 -Count 30
```

The script prints the HTTP status distribution and `/stats` snapshot. The exact accepted/rejected split depends on scheduling and database latency; the invariant is that notification saturation does not turn a successfully saved reservation into an HTTP failure. The waiting counter excludes the one notification currently being delivered.

One local run used capacity 2, a one-second sender delay, and 30 burst requests: all 30 responses were `201`. Including the preceding one-key replay check in the same process, the counters after drain were 4 accepted, 27 rejected, 4 completed, and 0 queued. The 4 accepted are the one earlier confirmation plus three burst confirmations (one in flight and two waiting); the other 27 burst bookings were still confirmed but had their email rejected. The result is a scheduling-dependent observation, not a throughput guarantee.

## Shutdown guarantee

On graceful shutdown, the service closes the channel writer and waits for its single worker to finish every accepted item. This is a process-lifetime guarantee only: a crash, forced termination, or expiration of the host shutdown deadline may discard queued messages. The queue is not an outbox or durable broker.
