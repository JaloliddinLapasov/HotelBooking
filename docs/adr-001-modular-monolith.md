# ADR-001: Modular monolith

- **Status:** Accepted
- **Date:** 2026-12-08

## Context

P05 defines Rooms, Reservations, Payments, and Notifications as separate business contexts. P04 has one executable and concrete in-memory implementations that can leak across those boundaries. Splitting into services now would add deployment and network failure modes without a demonstrated need.

## Decision

Keep one deployable application and place each context in its own namespace and folder. Public contracts live at the module root; implementation details live under `Internal`. Reservations depends on the public Rooms and Notifications contracts. Notifications owns a small `Confirmation` message rather than receiving the Reservations `Reservation` object. Program composition is the only production code that chooses internal adapters. Architecture tests reject module dependencies on another module's internal namespace and the Notifications-to-Reservations dependency.

P07 adds module-owned EF Core contexts and PostgreSQL stores while retaining these contracts. The database tables have no cross-module foreign key.

## Consequences

- Modules can be tested and changed through their small contracts while the application still builds and runs as one program.
- Architecture checks guard namespace dependencies; they do not make C# `public` types in `Internal` namespaces inaccessible to arbitrary callers.
- Each module owns its own schema and data mapping. A later service split can replace contracts with network messages without changing booking rules.
