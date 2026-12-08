# P03 design notes
## Why design before code

The class diagram, sequence diagram, use cases, and activity diagram describe the first version's responsibilities and booking flow. They helped keep the booking rules separate from the details of how reservations and confirmations are handled.

# P04 design notes
## Refactoring

Refactoring changes the organization of the code while keeping the app's existing behavior the same. The P04 refactor moves the domain types into separate files, replaces concrete storage and notification dependencies with interfaces, and adds tests that protect the P03 behavior.

The normal demo keeps the same nine output lines. The race demo still demonstrates the known double-booking race; fixing it is outside P04.

## What our P03 code breaks

- `BookingService` requires the concrete `ReservationStore`. Replacing the in-memory list with a database would require changing the booking rules.
- `BookingService` requires `EmailSender`. Adding SMS or testing a failed notification would require changing the service.
- The service sends through the real sender in tests, so notification outcomes are difficult to control.
- The domain, storage, notification, and application code are all in one file, so an unrelated change touches the same source file.

## SOLID

- **Single responsibility:** `DateRange` owns date rules; `BookingService` owns booking rules; notification senders own notification delivery.
- **Open/closed:** add `SmsNotificationSender` by implementing `INotificationSender`; existing booking logic stays unchanged.
- **Liskov substitution:** any `INotificationSender` implementation can be passed to `BookingService`.
- **Interface segregation:** `INotificationSender` has only the confirmation operation the service needs.
- **Dependency inversion:** `BookingService` depends on `IReservationStore` and `INotificationSender`, not their concrete implementations.

## Target design

`BookingService` uses the `IReservationStore` and `INotificationSender` contracts. `InMemoryReservationStore`, `EmailNotificationSender`, `SmsNotificationSender`, and the test-only fake implement those contracts. The composition root in `Program.cs` chooses the production in-memory store and email sender.

See the **Classes - after** page in `diagrams.drawio`.

## Proof

The eight tests cover the six P03 behavior checks plus R6 notification failure and the new SMS sender. The notification failure is returned as `NotificationFailed` while the reservation remains saved and `Accepted`. The tests, normal demo, and race demo are run after the refactor to verify behavior.

# P05 design notes
## Bounded contexts

P05 is design-only; it does not change the P04 code. [quality-scenarios.md](quality-scenarios.md) makes six quality goals measurable. [contexts.md](contexts.md) defines the hotel vocabulary, the Rooms, Reservations, Payments, and Notifications contexts, their eight rule owners, and the contracts between them. The **Context map** page in `diagrams.drawio` visualizes the three context boundaries.

The Reservations context owns booking and reservation status. Notifications owns message status and receives a `ReservationConfirmed` announcement only after a booking is saved. Therefore a delivery failure cannot change or cancel a reservation.

# P06 design notes
## Modular monolith

The P06 refactor places each P05 context in a module namespace and folder. Public contracts stay at the module root and adapters live under `Internal`. `Reservations` accepts the public Rooms and Notifications contracts; the notification message is a `Confirmation` value, not a `Reservation`, so the dependency does not point back into Reservations. Program wiring chooses the in-memory implementations. Architecture tests reject module dependencies on another module's internal namespace.

Payments has its own `IPaymentService` and `PaymentStatus` contract with a simulated implementation: a positive amount is Paid; zero or a negative amount is Declined. Booking does not call it yet; the booking saga uses it in P17.

See [adr-001-modular-monolith.md](adr-001-modular-monolith.md) and the **Modules** page in `diagrams.drawio`.

# P07 design notes
## HTTP API and PostgreSQL

The API contract is defined in [openapi.yaml](openapi.yaml) and served at `/openapi.yaml`. The HTTP layer is outside the four modules and calls Reservations through a request-scoped unit of work. Room and reservation EF Core contexts and PostgreSQL tables are owned by their respective modules; `db/init.sql` creates the tables and seeds R7 and R8 without a cross-module foreign key.

`docker-compose.yml` runs PostgreSQL 18 with a persistent volume. `HOTEL_DB_PORT` selects the local published port and must match the port used by the app. Booking validation stays in `BookingService`; HTTP errors map its outcomes to stable RFC 9457-style problem responses.

The P07 API uses cursor pagination by textual room number, with a default page size of 20 and a maximum of 100. The capacity estimates in [capacity.md](capacity.md) are assumptions, not measured performance.

# P08 design notes
## Availability cache and measurement

The API caches the complete free-room result by stay, using `availability:{version}:{checkIn}:{checkOut}` in Redis with a 30-second TTL. Pagination is applied after cache lookup. Every successful reservation or cancellation increments the shared version; late fills remain under their original version. Redis only serves availability reads: booking always checks and writes PostgreSQL. `/stats` reports process-local searches, reservation-store calls, cache hits, and misses; [cache-experiment.md](cache-experiment.md) records the reproducible baseline and cached measurements.

# P09 design notes
## Concurrent booking integrity

The initial overlap check remains a fast user-facing refusal, but it is not the integrity boundary. `InMemoryReservationStore.Save` checks and inserts under one lock, while PostgreSQL enforces the same half-open date-range rule with a partial GiST exclusion constraint. The store maps only PostgreSQL exclusion violations to `OverlapRejectedException`; `BookingService` maps that rejection to `Unavailable` (HTTP 409). Database-generated reservation IDs remain unique across app instances.

The race harness and its observed interleaving are in [interleaving.md](interleaving.md); the comparison of the four locking strategies is in [adr-003-booking-concurrency.md](adr-003-booking-concurrency.md).

# P10 bounded notification processing
Confirmed bookings enqueue their email in a bounded channel and return without waiting for delivery. Queue-full notifications are counted and rejected while the booking remains accepted. Graceful host shutdown completes the channel and waits for the worker to drain it, subject to the host shutdown timeout. See [adr-004-notification-concurrency.md](adr-004-notification-concurrency.md) and [queue-trace.md](queue-trace.md).

# P11 safe retry
`Idempotency-Key` claims and reservation inserts share a PostgreSQL transaction. A duplicate-key unique violation is handled only after rolling back that transaction; the stored hash selects either the original 201 response or a 422 mismatch. The API retry helper uses capped exponential full jitter, a five-attempt ceiling, and an overall deadline. See [adr-005-idempotent-booking.md](adr-005-idempotent-booking.md).

# P12a read replica
PostgreSQL streams WAL asynchronously to a physical read replica. Reservation detail reads and availability cache misses use the replica by default, while a successful booking or cancellation issues a five-second HttpOnly cookie that routes that client's follow-up reads to the primary. `hotel-read-from` makes the selected source observable, and [replica-lag.md](replica-lag.md) records three burst measurements. See [adr-006-read-replica.md](adr-006-read-replica.md).

# P12b two database owners and 2PC
Hotel reservations and guest balances live in separate PostgreSQL databases. The selectable `two-phase` workflow prepares `booking-R###` and `payment-R###`, persists its decision on the hotel primary before resolving either prepared transaction, and runs a recovery worker for leftovers. The P12b trace and coordination cost are in [two-databases.md](two-databases.md) and [two-phase-cost.md](two-phase-cost.md); see [ADR-007](adr-007-two-phase-commit.md).

# P12c saga, outbox, and version vectors
The default booking workflow persists a room hold and saga state, calls an idempotent card-company adapter, rechecks `rooms.in_service`, and confirms with an outbox row in one hotel transaction. Recovery advances incomplete work and compensates a charge if the room cannot be confirmed. The Redis Streams relay is at-least-once and the email consumer deduplicates by note ID. Special requests persist text and a sorted per-machine version vector; stale or concurrent writes return 409 rather than silently overwriting one another. Live traces and the clash table are in [saga-trace.md](saga-trace.md), [outbox-trace.md](outbox-trace.md), and [clash-report.md](clash-report.md); see [ADR-008](adr-008-saga-outbox.md).
