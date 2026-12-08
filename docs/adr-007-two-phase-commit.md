# ADR-007: Demonstrate atomic booking across two PostgreSQL databases

- **Status:** Accepted for the P12b workflow
- **Date:** 2026-12-08

## Context

Hotel reservation state and guest balances belong to separate database owners. A reservation must not be committed while its deposit is rolled back, and a deposit must not remain taken when the booking cannot be committed.

## Decision

Keep the P12b coordinator as an executable workflow selected with `HOTEL_BOOKING_WORKFLOW=two-phase`. It prepares `booking-R###` and `payment-R###`, writes a durable commit/abort decision on the hotel primary, then commits or rolls back the prepared transactions. The recovery worker resolves any remaining prepared transactions from that decision; a missing decision defaults to abort.

The production default is the P12c saga, selected by `HOTEL_BOOKING_WORKFLOW=saga`.

## Consequences

- P12b demonstrates atomic completion and the required durable decision ordering.
- PostgreSQL prepared transactions hold resources across the coordinator boundary and require prepared-transaction capacity plus recovery.
- The workflow is intentionally selectable so the P12b design remains testable without replacing P12c's default.
