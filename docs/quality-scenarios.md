# Quality scenarios

## Stakeholders

| Who | What they care about |
|---|---|
| Guest | Finds a free room quickly; never loses a booking. |
| Receptionist | Never promises one room twice; can cancel at the desk. |
| Hotel manager (the domain expert) | Knows the rules; wants deposits and SMS soon. |
| Development team | Can change one area without breaking the others. |
| Email/SMS and payment providers | Outside systems that can be slow or down. |

## S1 · Performance: free-room search

| Part | S1 |
|---|---|
| Source | 200 guests |
| Stimulus | They search for free rooms for 12–14 November |
| Environment | Within one minute |
| Artifact | `BookingService.FindFreeRooms` |
| Response | Return the correct free rooms |
| Measure | p95 response time ≤ 1 second |
| Checked in | P08 (cache), P23 (load test) |

## S2 · Data integrity: simultaneous bookings

| Part | S2 |
|---|---|
| Source | 100 pairs of guests |
| Stimulus | Each pair books the same room and nights at the same moment |
| Environment | Concurrent requests against the hotel |
| Artifact | Reservation booking decision and persistence |
| Response | Accept only one booking in each pair |
| Measure | Exactly one Confirmed reservation per pair; 0 double bookings |
| Checked in | P09 |

## S3 · Availability: confirmation provider outage

| Part | S3 |
|---|---|
| Source | The email provider |
| Stimulus | It stops answering |
| Environment | For 10 minutes, during normal bookings |
| Artifact | `BookingService.Reserve` and the notification sender |
| Response | Keep every valid booking Accepted and saved; report the failed message |
| Measure | 0 lost bookings; every failed message is counted |
| Checked in | P04 (R6 test, done) and P10 |

## S4 · Security: reservation privacy

| Part | S4 |
|---|---|
| Source | A guest |
| Stimulus | Tries 100 times to read another guest's reservation |
| Environment | Through the reservation lookup interface |
| Artifact | Reservation read endpoint and access check |
| Response | Do not reveal another guest's reservation |
| Measure | 0 reservations shown to the wrong guest |
| Checked in | P21 |

## S5 · Modifiability: add SMS confirmations

| Part | S5 |
|---|---|
| Source | The hotel manager |
| Stimulus | Requests SMS confirmations |
| Environment | While preserving existing booking behavior |
| Artifact | Notification sender integration |
| Response | Add SMS without editing `BookingService` |
| Measure | `BookingService` is unchanged; at most 2 files change |
| Checked in | P04 (SMS sender, done) |

## S6 · Sustainability: search energy use

| Part | S6 |
|---|---|
| Source | The same 1,000 completed searches |
| Stimulus | Run before and after a search change |
| Environment | Comparable server and search data |
| Artifact | Free-room search and its data access |
| Response | Complete the same useful work with less energy |
| Measure | At least 20% fewer watt-hours per 1,000 completed searches |
| Checked in | P08 and P24 |
