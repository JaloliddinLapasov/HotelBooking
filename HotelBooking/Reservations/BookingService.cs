using System.Threading;
using HotelBooking.Notifications;
using HotelBooking.Rooms;

namespace HotelBooking.Reservations;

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

        var reservation = new Reservation(store.NextReservationId, guest, room, stay);
        try
        {
            store.Save(reservation);
        }
        catch (OverlapRejectedException)
        {
            return new("Unavailable");
        }

        try
        {
            notifications.SendConfirmation(new Confirmation(
                reservation.Id,
                reservation.Guest.Email,
                reservation.Room.Number,
                reservation.Stay.CheckIn,
                reservation.Stay.CheckOut));
        }
        catch (NotificationDeliveryException)
        {
            return new("Accepted", reservation.Id, NotificationFailed: true);
        }

        return new("Accepted", reservation.Id);
    }

    public Reservation? FindReservation(string reservationId) => store.Find(reservationId);

    public bool Cancel(string reservationId)
    {
        var reservation = store.Find(reservationId);
        if (reservation is null || !reservation.Cancel())
        {
            return false;
        }

        store.Update(reservation);
        return true;
    }
}
