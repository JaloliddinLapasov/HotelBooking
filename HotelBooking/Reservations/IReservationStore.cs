using HotelBooking.Rooms;

namespace HotelBooking.Reservations;

public interface IReservationStore
{
    int Count { get; }
    string NextReservationId { get; }
    bool HasOverlap(Room room, DateRange stay);
    void Save(Reservation reservation);
    void Update(Reservation reservation);
    Reservation? Find(string id);
    int CountConfirmed(Room room, DateRange stay);
}
