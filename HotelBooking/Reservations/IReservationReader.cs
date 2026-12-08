using HotelBooking.Rooms;

namespace HotelBooking.Reservations;

public interface IReservationReader
{
    ReservationReadModel? Find(string id, bool readFromPrimary);
    IReadOnlyList<Room> FindFreeRooms(DateRange stay, bool readFromPrimary);
}

public sealed record ReservationReadModel(
    string Id,
    string GuestName,
    string GuestEmail,
    string Room,
    DateOnly CheckIn,
    DateOnly CheckOut,
    string Status,
    string? SpecialRequest = null,
    IReadOnlyDictionary<string, int>? Version = null);
