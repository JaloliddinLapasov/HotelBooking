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

    public BookingResult Reserve(Guest guest, Room room, DateRange stay, bool deferNotification = false)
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

        var result = new BookingResult("Accepted", reservation.Id);
        return deferNotification ? result : SendConfirmation(result, reservation);
    }

    public BookingResult SendConfirmation(BookingResult result)
    {
        if (result.Outcome != "Accepted" || result.ReservationId is null)
        {
            throw new ArgumentException("Only an accepted booking can send a confirmation.", nameof(result));
        }

        var reservation = store.Find(result.ReservationId)
            ?? throw new InvalidOperationException($"Reservation {result.ReservationId} was not found.");
        return SendConfirmation(result, reservation);
    }

    private BookingResult SendConfirmation(BookingResult result, Reservation reservation)
    {
        try
        {
            notifications.SendConfirmation(new Confirmation(
                reservation.Id,
                reservation.Guest.Email,
                reservation.Room.Number,
                reservation.Stay.CheckIn,
                reservation.Stay.CheckOut));
            return result;
        }
        catch (NotificationDeliveryException)
        {
            return result with { NotificationFailed = true };
        }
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
