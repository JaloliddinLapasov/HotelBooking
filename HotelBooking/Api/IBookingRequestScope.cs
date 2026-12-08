using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public interface IBookingRequestScope
{
    IReadOnlyList<Room> Rooms { get; }
    BookingService Bookings { get; }
}
