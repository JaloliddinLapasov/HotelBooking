# Requirements: hotel booking app, version 1

## R1 · Search
A guest or receptionist can list the rooms that are free for given dates.
Check: empty hotel, 12–14 November → R7, R8.

## R2 · Book
A guest or receptionist can book a free room. The app answers with a reservation id.
Check: Maya books R7 for 12–14 November → Accepted R101.

## R3 · Refuse a clash
A room cannot be booked by two guests for any shared night.
Check: after Maya books R7 for 12–14 November, Omar requests 13–15 November → Unavailable.

## R4 · Cancel
A guest or receptionist can cancel a booking, freeing its room for those nights.
Check: Maya cancels R101 → R7 is free again for 12–14 November.

## R5 · View a booking
A receptionist can look up a booking by its reservation id.
Check: look up R101 → Maya, R7, 12–14 November, Confirmed.

## R6 · Keep bookings when a confirmation fails
If confirmation cannot be sent, the booking stays saved and Accepted, and the failure is reported.
Check: Maya books R7 while the notification sender fails → Accepted R101, notification failure reported, one reservation saved.