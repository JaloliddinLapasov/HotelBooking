# P12b: two database owners

The Compose stack keeps hotel reservations and guest balances in separate PostgreSQL databases. The `db` service owns rooms, reservations, idempotency keys, saga state, and the outbox. The `payments` service owns accounts, deposits, and card-company charge/refund records. The databases have separate volumes and do not use cross-database foreign keys.

The hotel API connects to both stores, but neither database can commit the other's local transaction. P12b demonstrates the atomic option with PostgreSQL prepared transactions and a durable hotel-side decision log. P12c's default workflow uses a saga instead: each system commits locally, and a failed later step is compensated. Select the P12b path with `HOTEL_BOOKING_WORKFLOW=two-phase`; the default is `saga`.

The separate payments database is intentionally small and local for the exercise. In production, the card company would normally be an external service with its own API and operational boundary, not a database available to the hotel application.

Apply additive schema changes to existing volumes without removing the volumes:

```powershell
Get-Content -Raw db\init.sql | docker compose exec -T db psql -v ON_ERROR_STOP=1 -U hotel -d hotel -f -
Get-Content -Raw db\payments.sql | docker compose exec -T payments psql -v ON_ERROR_STOP=1 -U hotel -d payments -f -
```

See [two-phase-cost.md](two-phase-cost.md), [saga-trace.md](saga-trace.md), and [adr-007-two-phase-commit.md](adr-007-two-phase-commit.md).
