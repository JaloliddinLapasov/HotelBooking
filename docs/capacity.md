# Capacity estimate: hotel booking app

These are estimates from assumptions, not measurements. P08 measures the running app.

## Assumptions

| Assumption | Value | Reason |
|---|---:|---|
| Visitors per day | 1,440 | About one visitor a minute |
| Searches per visitor | 20 | Each visitor tries several dates |
| Bookings per day | 20 | Forty rooms, most stays are two nights |
| Peak factor | 10 | Busy minutes compared with the average |
| Rooms | 40 | One availability query per room per search |
| Reservation row size | 600 bytes | One reservation plus its index |
| Search answer size | 2 KB | One search answer as JSON |
| Room photos | 2,000 KB | Ten 200 KB photos on the booking page |
| Seconds per day | 86,400 | 24 × 60 × 60 |

## Results

| Number | Calculation | Result |
|---|---|---:|
| Searches, average | 1,440 × 20 ÷ 86,400 s | 0.33 per second |
| Searches, peak | 0.33 × 10 | 3.33 per second (200 per minute) |
| Database queries, peak | 3.33 × 40 rooms | 133 per second |
| Reservation storage | 20 × 365 × 600 bytes | 4.38 MB per year |
| Bandwidth, peak | 3.33 × 2 KB; 0.17 × 2,000 KB | 6.67 KB/s search answers; 333 KB/s photos |

## To measure later

- p95 of 1,000 searches for 12–14 November, target ≤ 1 second (P08).
- Database queries per search (`GET /stats`) (P08).
