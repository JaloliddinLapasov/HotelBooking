# P12c: special-request version-vector clash

Reservations store `special_request` and a JSONB version vector together. The API's `PUT /reservations/{id}/special-request` accepts the new text and the writer's observed vector. The server compares the submitted vector with the stored vector while holding the reservation row lock. If the submitted vector equals or dominates the stored vector, the write is accepted and `HOTEL_NODE_ID` is incremented. A stale or concurrent vector returns 409 with the current request and vector; the server does not silently choose or merge conflicting text.

## Local HTTP check

On `R142`, an update with an empty vector stored `Quiet room` and returned `{"hotel":1}`. A second update based on the same empty vector returned 409 `VersionConflict`, preserving `Quiet room` and the stored vector. The reservation read returned the same text and vector from the primary during the read-your-writes window.

The vector comparison tests also verify the concurrent case:

| Candidate | Stored | Relation | Result |
|---|---|---|---|
| `{"A":2,"B":2}` | `{"A":2,"B":1}` | Candidate dominates | Accept, then increment local node |
| `{"A":3,"B":0}` | `{"A":2,"B":1}` | Concurrent | Conflict |
| `{"A":2,"B":1}` | `{"A":2,"B":2}` | Candidate is dominated | Conflict |

Machine keys are serialized in sorted order. Counters must be non-negative and machine identifiers are limited to 64 characters.
