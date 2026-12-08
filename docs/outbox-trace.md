# P12c: outbox and email trace

The reservation confirmation event is inserted in the same hotel transaction that confirms the reservation. The relay locks the oldest unsent row with `FOR UPDATE SKIP LOCKED`, publishes to the Redis Stream `notes`, then marks the row sent. Publishing first prevents loss but permits replay if the relay stops before the database commit. The email consumer records the outbox note ID in `emails` and acknowledges the stream entry after the database transaction commits.

## Local crash/replay check

For reservation `R146`, the test process was configured with `HOTEL_CRASH_BEFORE_MARK=1`. It published outbox note `9002` and exited before marking the row. The persisted state showed `outbox.sent = false`; the stream contained the original entry. After restart, the relay published note `9002` again and marked the row sent. The email log contained exactly one row for note `9002`, even though the stream contained two entries for that note ID.

The ordinary `R142` success trace also showed an outbox row (`9001`) marked sent and one matching email-log row.

This is at-least-once delivery with consumer-side deduplication, not an exactly-once guarantee for an external email provider. A production sender should also use the note ID as its provider idempotency key where supported.
