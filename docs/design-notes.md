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
