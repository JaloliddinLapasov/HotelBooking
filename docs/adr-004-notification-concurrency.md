# ADR-004: Bound confirmation work outside the booking request

- **Status:** Accepted
- **Date:** 2026-12-10

## Context

A synchronous confirmation sender makes the request wait for mail delivery. A slow or unavailable sender therefore increases booking latency even after the reservation has been committed. Moving delivery to the background needs an explicit overload policy and shutdown behavior.

## Options considered

| Model | Latency / throughput | Overload and delivery behavior |
|---|---|---|
| Send synchronously in the request | Request latency includes the full sender delay; simple ordering | No queue or hidden backlog, but sender availability controls request completion. |
| Spawn an unbounded task per booking | Low initial request latency | No backpressure; a burst can allocate unbounded tasks and memory. Process shutdown can abandon tasks. |
| Unbounded in-process queue | Low request latency and one or more consumers | Work accumulates without a bound when arrival rate exceeds service rate; shutdown is process-local. |
| Bounded queue that waits for space | Latency is low only while the queue has room | Saturation propagates the sender delay back into booking requests. |
| Bounded queue that rejects excess notifications | Booking latency is independent of email duration | A full queue loses the confirmation and increments a visible rejection counter; the reservation remains confirmed. |
| Durable external broker | Low request latency with persistent backlog and independent consumers | Adds broker operation, deployment, and delivery semantics; justified when process-local loss is unacceptable. |

## Decision

Use a bounded `System.Threading.Channels` queue with one hosted worker. The queue uses non-blocking `TryWrite`; if it is full, the notification is rejected and counted while the booking remains accepted. `/stats` exposes accepted, rejected, completed, and waiting queue counts. `HOTEL_EMAIL_SECONDS` simulates sender delay; queue capacity defaults to 100 and can be set with `HOTEL_NOTIFICATION_QUEUE_CAPACITY`.

On graceful shutdown, the hosted service completes the writer and waits for the worker to finish all accepted items. This guarantees drain only while the process remains alive and the host shutdown deadline is not exceeded. It is not durable across a crash or forced termination.

## Consequences

- The API no longer waits for email delivery; queue rejection does not roll back a confirmed reservation.
- An accepted notification is in memory only. Use a transactional outbox or durable broker if confirmations must survive a process crash.
- A single worker preserves order and avoids concurrent use of the simulated sender; increasing parallelism would require an explicit delivery-order decision.
- `tools\burst.ps1` exercises queue backpressure; [queue-trace.md](queue-trace.md) describes the deterministic worker/queue trace.
