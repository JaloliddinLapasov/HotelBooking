# P12c: booking saga trace

The production default (`HOTEL_BOOKING_WORKFLOW=saga`) reserves the room as `Pending`, charges the card company using an idempotent request ID, asks the front desk whether the room is still in service, then confirms and writes the outbox event atomically. A declined deposit releases the hold; a failed front-desk check refunds the charge before releasing the room. A recovery worker advances persisted incomplete saga states.

## Local live traces

| Reservation | Input | State/outcome | Payment and HTTP result |
|---|---|---|---|
| `R142` | Two nights, EUR 240 | `done`, `Booked`, `Confirmed` | Charge recorded; account EUR 500 → 260; HTTP 201; outbox note `9001` delivered |
| `R143` | Ali, two nights, EUR 240 | `done`, `DepositDeclined`, `Cancelled` | Card refusal; HTTP 402; room hold released |
| `R144` | Closed card, one night | `done`, `DepositDeclined`, `Cancelled` | Closed account refused; HTTP 402 |
| `R145` | Two nights, process killed after charge | Restart recovered to `compensated`, `RoomWithdrawn`, `Cancelled` | Idempotent charge replay, EUR 240 refund; account restored to EUR 500 |

For `R145`, the first process had persisted `room_reserved` and the successful charge, then stopped at `HOTEL_CRASH_AFTER_CHARGE=1`. The room was marked out of service before restarting the API. Recovery retried the same charge request safely, observed the room withdrawal, issued `r-R145`, and released the reservation.

The IDs and rows above are from a local integration run, not permanent seed data. [adr-008-saga-outbox.md](adr-008-saga-outbox.md) records why the saga is the active workflow.
