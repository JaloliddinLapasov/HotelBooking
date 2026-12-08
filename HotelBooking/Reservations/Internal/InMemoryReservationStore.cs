using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Reservations.Internal;

public class InMemoryReservationStore : IReservationStore
{
    private readonly List<Reservation> _rows = [];
    private readonly object _gate = new();
    private int _lastReservationId = 100;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _rows.Count;
            }
        }
    }

    public string NextReservationId => $"R{Interlocked.Increment(ref _lastReservationId)}";

    public bool HasOverlap(Room room, DateRange stay)
    {
        lock (_gate)
        {
            return _rows.Any(row => row.Blocks(room, stay));
        }
    }

    public void Save(Reservation reservation)
    {
        lock (_gate)
        {
            if (_rows.Any(row => row.Blocks(reservation.Room, reservation.Stay)))
            {
                throw new OverlapRejectedException("The room is already booked for part of this stay.");
            }

            _rows.Add(reservation);
        }
    }

    public void Update(Reservation reservation)
    {
    }

    public Reservation? Find(string id)
    {
        lock (_gate)
        {
            return _rows.FirstOrDefault(row => row.Id == id);
        }
    }

    public int CountConfirmed(Room room, DateRange stay)
    {
        lock (_gate)
        {
            return _rows.Count(row => row.Blocks(room, stay));
        }
    }
}
