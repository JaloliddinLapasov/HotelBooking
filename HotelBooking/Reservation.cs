namespace HotelBooking;

public class Reservation(string id, Guest guest, Room room, DateRange stay)
{
    public string Id { get; } = id;
    public Guest Guest { get; } = guest;
    public Room Room { get; } = room;
    public DateRange Stay { get; } = stay;
    public ReservationStatus Status { get; private set; } = ReservationStatus.Confirmed;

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
