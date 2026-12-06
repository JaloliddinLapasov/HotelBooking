# Hotel contexts

## Words

| Word | Meaning here | Name in our code |
|---|---|---|
| Guest | The person who books, such as Maya | `Guest` |
| Room | A hotel room identified by its number, such as R8 | `Room(Number, Type)` |
| Room type | The category of a room, such as Standard or Deluxe | `Room.Type` |
| Nightly price | The price charged for one night | Not in code yet |
| Out of service | A room temporarily unavailable to guests | Not in code yet |
| Stay | Check-in to check-out, half-open; 12–14 Nov means the nights of the 12th and 13th | `DateRange(CheckIn, CheckOut)` |
| Reservation | A guest's room and stay promise, with an id such as R101 and a status | `Reservation(Id, Guest, Room, Stay, Status)` |
| Confirmed | The room is promised to this guest for the stay | `ReservationStatus.Confirmed` |
| Cancelled | The promise is withdrawn; its nights are free again | `ReservationStatus.Cancelled` |
| Book | Request a room for a guest and stay | `BookingService.Reserve` |
| Cancel | Withdraw a reservation | `BookingService.Cancel` |
| Free rooms | Rooms without a Confirmed reservation overlapping the stay | `BookingService.FindFreeRooms` |
| Deposit | Money collected toward the stay; 30% of its price | Not in code yet |
| Paid | The deposit was received | Not in code yet |
| Declined | The deposit request was rejected | Not in code yet |
| Confirmation message | The booking details sent to tell a guest what happened | `INotificationSender.SendConfirmation(reservation)` |
| Sent | The message provider accepted/delivered the message | Not in code yet |
| Failed | Delivery failed; this does not change the reservation | Not in code yet |

## Four contexts

### Rooms (Inventory)

**Job:** Knows which rooms the hotel sells.

| Word | Meaning in Rooms |
|---|---|
| Room | A room for sale, with its inventory identity |
| Room type | The room's category, such as Deluxe |
| Nightly price | The amount charged for one night |
| Out of service | The room is not offered to guests |

**Rules this context owns**

- A room that is out of service is not offered to guests.
- The nightly price depends on room type; Deluxe costs more than Standard.

**Needs from other contexts:** Nothing.

**Tells other contexts:** The room list, including each room's number, type, nightly price, and service availability.

### Reservations

**Job:** Decides whether a guest gets a room for some nights, and keeps every reservation.

| Word | Meaning in Reservations |
|---|---|
| Stay | Check-in to check-out, half-open: 12–14 Nov is the nights of the 12th and 13th |
| Reservation | Guest + room number + stay + status, with an id such as R101 |
| Confirmed | The room is promised to this guest for these nights |
| Cancelled | The promise is withdrawn; the nights are free again |
| Guest | The person to whom the room is promised |
| Book | Check availability and create a reservation |
| Cancel | Withdraw a reservation |
| Free rooms | Rooms without an overlapping Confirmed reservation |

**Rules this context owns**

- A room never has two Confirmed reservations that share a night.
- Check-out must be after check-in.
- Cancelling a reservation frees its nights for new bookings.

**Needs from other contexts:** The room list and availability from Rooms; a deposit outcome from Payments.

**Tells other contexts:** A deposit request to Payments and a `ReservationConfirmed` announcement to Notifications after saving a booking.

### Payments

**Job:** Takes deposits and records whether they were paid.

| Word | Meaning in Payments |
|---|---|
| Deposit | Money collected toward a stay |
| Paid | The deposit was received |
| Declined | The deposit request was rejected |

**Rules this context owns**

- The deposit is 30% of the stay's price.
- Only a Paid deposit can be refunded.

**Needs from other contexts:** The stay's room nightly price from Rooms, passed in the quoted stay price from Reservations, plus the reservation id.

**Tells other contexts:** Whether a deposit is Paid or Declined.

### Notifications

**Job:** Tells guests what happened, by email or SMS.

| Word | Meaning in Notifications |
|---|---|
| Confirmation message | A message containing the details the guest needs |
| Sent | The provider accepted/delivered the message |
| Failed | The provider could not deliver the message |

**Rules this context owns**

- A failed message is recorded as Failed and never changes the reservation.

**Needs from other contexts:** The `ReservationConfirmed` announcement and its guest-facing details from Reservations.

**Tells other contexts:** Nothing; delivery is the end of this notification flow. It records its own Sent or Failed status.

## Same word, different meaning

| Word | Rooms | Reservations | Payments | Notifications |
|---|---|---|---|---|
| Room | Inventory item R8 with type, price, and service availability | The room number on a reservation | Not used | Text in a message, such as “Room R8” |
| Status | In service / out of service | Confirmed / Cancelled | Paid / Declined | Sent / Failed |
| Cancel | Take a room off sale | Withdraw a reservation | Refund a deposit | Not used |

Each context owns its own model and status. If Notifications changed a shared reservation status to Failed after an SMS error, Maya could lose R7 even though her booking had succeeded. A notification failure changes only the message's status, never the reservation's Confirmed status.

## Rule owners

| Card | Rule | Owner | Why this owner |
|---|---|---|---|
| 1 | A room never has two Confirmed reservations that share a night. | Reservations | It keeps every reservation for a room, so it can check them together. |
| 2 | Check-out must be after check-in. | Reservations | Stay is a Reservations concept, and invalid dates must be refused before booking. |
| 3 | Cancelling a reservation frees its nights for new bookings. | Reservations | It knows which reservations are Confirmed and which are Cancelled. |
| 4 | A room that is out of service is not offered to guests. | Rooms | Rooms knows which inventory is available for sale. |
| 5 | The nightly price depends on room type (Deluxe costs more than Standard). | Rooms | Rooms owns each room's type and nightly price. |
| 6 | The deposit is 30% of the stay's price. | Payments | The deposit calculation is a money rule; Payments uses the stay price based on Rooms' nightly rate. |
| 7 | Only a Paid deposit can be refunded. | Payments | Payments owns the deposit and its Paid or Declined status. |
| 8 | A failed message is recorded as Failed and never changes the reservation. | Notifications | Notifications owns message delivery status; Reservations owns reservation status. |

## Between contexts

### Reservations → Rooms: ask which rooms exist

- **Sent when:** Searching free rooms or checking a room for a booking.
- **What Reservations sends:** The requested stay dates and, when booking, the selected room number.
- **The answer and its fields:** Matching rooms with room number, type, nightly price, and out-of-service state.
- **Never crosses:** Guest details, reservation status, or payment status.

### Reservations → Payments: ask to take a deposit

- **Sent when:** A booking flow needs a deposit.
- **What Reservations sends:** Reservation id and quoted stay price.
- **The answer and its fields:** `Paid` or `Declined`, associated with that reservation id.
- **Never crosses:** Notification delivery status or the full Reservations model.

### Reservations → Notifications: announce `ReservationConfirmed`

- **Sent when:** After the reservation is saved as Confirmed; Reservations does not wait for message delivery.
- **What Reservations sends:** `ReservationConfirmed` with `ReservationId`, `GuestEmail`, `RoomNumber`, `CheckIn`, and `CheckOut`.
- **The answer and its fields:** No synchronous answer. Notifications records its own message and `Sent` or `Failed` delivery status.
- **Never crosses:** The `Reservation` object, payment details, or permission to change reservation status.
