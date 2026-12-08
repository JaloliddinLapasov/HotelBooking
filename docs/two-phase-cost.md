# P12b: two-phase commit cost and trace

## Successful local trace

The live Compose check selected `HOTEL_BOOKING_WORKFLOW=two-phase` and booked one night for `p12b-2pc-20261208@example.com`.

| Step | Result |
|---|---|
| Reservation | `R147`, `Confirmed` |
| Prepared transaction IDs | `booking-R147`, `payment-R147` |
| Durable decision | `R147: commit` |
| Payment | EUR 120; the test account changed from EUR 500 to EUR 380 |
| HTTP result | 201 Created |

The coordinator prepares both participants, writes the decision on the hotel primary, then commits the prepared transactions. The decision must be durable before either participant commits. If a participant fails after the commit decision, recovery completes the remaining commit instead of changing the decision.

The live recovery check also prepared a payment transaction with a durable `commit` decision and verified that the worker committed it. A second prepared transaction without a decision was rolled back by the documented default-abort rule; both test transactions left no prepared GIDs behind.

## Refusal trace

Ali's seeded balance is EUR 100, below the EUR 240 deposit for a two-night request. The live request returned 402 and created neither a reservation nor a payment row. Since the payment participant refused before the prepare phase, both ordinary transactions were rolled back and no 2PC decision was needed.

## Coordination cost

The successful path adds two local transactions, two `PREPARE TRANSACTION` operations, one durable decision write, and two `COMMIT PREPARED` operations. It also retains locks and prepared state while the coordinator crosses the database boundary. This increases latency and requires `max_prepared_transactions` plus an always-available recovery process; a coordinator outage can leave resources prepared.

These are operation counts from the protocol, not a latency benchmark. The local smoke test validates ordering and data outcomes but does not claim production throughput or tail latency. P12c's default saga avoids cross-database prepared transactions, at the cost of making compensation and intermediate states explicit.
