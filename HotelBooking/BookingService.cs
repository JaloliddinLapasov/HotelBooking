namespace HotelBooking;

public class BookingService(
    IReadOnlyList<Room> rooms,
    IReservationStore store,
    INotificationSender notifications,
    int slowStepMs = 0)
{
    public IReadOnlyList<Room> FindFreeRooms(DateRange stay) =>
        rooms.Where(room => !store.HasOverlap(room, stay)).ToList();

    public BookingResult Reserve(Guest guest, Room room, DateRange stay)
    {
        if (!stay.IsValid())
        {
            return new("InvalidDates");
        }

        if (store.HasOverlap(room, stay))
        {
            return new("Unavailable");
        }

        Thread.Sleep(slowStepMs);

        var reservation = new Reservation($"R{101 + store.Count}", guest, room, stay);
        store.Save(reservation);

        try
        {
            notifications.SendConfirmation(reservation);
        }
        catch (NotificationDeliveryException)
        {
            return new("Accepted", reservation.Id, NotificationFailed: true);
        }

        return new("Accepted", reservation.Id);
    }

    public Reservation? FindReservation(string reservationId) => store.Find(reservationId);

    public bool Cancel(string reservationId) => store.Find(reservationId)?.Cancel() ?? false;
}
