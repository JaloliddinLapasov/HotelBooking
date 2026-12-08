using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public interface IBookingRequestScope
{
    IReadOnlyList<Room> Rooms { get; }
    BookingService Bookings { get; }
    BookingExecution Reserve(
        Guest guest,
        Room room,
        DateRange stay,
        string? idempotencyKey,
        string requestHash);
}
