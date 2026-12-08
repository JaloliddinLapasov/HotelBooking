using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public sealed class BookingRequestScope : IBookingRequestScope
{
    public BookingService Bookings { get; }
    public IReadOnlyList<Room> Rooms { get; }

    public BookingRequestScope(
        IRoomCatalog roomCatalog,
        IReservationStore reservationStore,
        INotificationSender notificationSender,
        int slowStepMs = 0)
    {
        Rooms = roomCatalog.All();
        Bookings = new BookingService(Rooms, reservationStore, notificationSender, slowStepMs);
    }

}
