using HotelBooking.Rooms;

namespace HotelBooking.Reservations;

public class Reservation(
    string id,
    Guest guest,
    Room room,
    DateRange stay,
    ReservationStatus status = ReservationStatus.Confirmed)
{
    public string Id { get; } = id;
    public Guest Guest { get; } = guest;
    public Room Room { get; } = room;
    public DateRange Stay { get; } = stay;
    public ReservationStatus Status { get; private set; } = status;

    public bool Blocks(Room room, DateRange stay) =>
        Status == ReservationStatus.Confirmed && Room == room && Stay.Overlaps(stay);

    public bool Cancel()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return false;
        }

        Status = ReservationStatus.Cancelled;
        return true;
    }
}
