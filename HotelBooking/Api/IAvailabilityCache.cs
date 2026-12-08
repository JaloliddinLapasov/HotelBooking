using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public interface IAvailabilityCache
{
    AvailabilityCacheLookup Get(DateRange stay);
    void Set(DateRange stay, string version, IReadOnlyList<Room> rooms);
    void Invalidate();
}

public sealed record AvailabilityCacheLookup(string Version, IReadOnlyList<Room>? Rooms);
