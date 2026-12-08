# P12a replica lag

Run `tools\replica-lag.ps1` with the Compose PostgreSQL primary and replica running. It creates a temporary probe table, inserts three separate bursts of 200,000 rows with a 100-byte payload, samples replication immediately after each commit and one second later, checks replica row visibility, then drops the table. The report includes PostgreSQL's `replay_lag` estimate, WAL byte distance, and time until all rows from that burst are visible.

## Local measurement

Run date: 2026-12-08, local Docker Compose, three 200,000-row bursts.

| Sample | `replay_lag` | WAL bytes behind | Rows visible | Visibility time |
|---|---:|---:|---:|---:|
| Quiet | NULL | 0 | — | — |
| Burst 1, immediately | 249 ms | 10,168,272 | — | — |
| Burst 1, one second later | 106 ms | 0 | 200,000 | 554 ms |
| Burst 2, immediately | 275 ms | 11,756,232 | — | — |
| Burst 2, one second later | 6 ms | 0 | 200,000 | 585 ms |
| Burst 3, immediately | 101 ms | 8,415,968 | — | — |
| Burst 3, one second later | 113 ms | 0 | 200,000 | 584 ms |

`replay_lag` is PostgreSQL's time estimate for replaying a recent commit and may be `NULL` when the primary has no recent standby feedback; it is not a byte count and does not guarantee visibility of an arbitrary row. The LSN difference is the actual WAL byte distance at the sample. In these runs, each sampled backlog was zero and all 200,000 rows were visible on the replica within 554–585 ms after the immediate sample.
