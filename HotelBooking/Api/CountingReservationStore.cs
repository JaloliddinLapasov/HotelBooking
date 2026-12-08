using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public sealed class CountingReservationStore(
    IReservationStore store,
    AvailabilityStats stats) : IReservationStore
{
    public int Count => Query(() => store.Count);
    public string NextReservationId => Query(() => store.NextReservationId);

    public bool HasOverlap(Room room, DateRange stay) =>
        Query(() => store.HasOverlap(room, stay));

    public void Save(Reservation reservation) => Query(() => store.Save(reservation));

    public void Update(Reservation reservation) => Query(() => store.Update(reservation));

    public Reservation? Find(string id) => Query(() => store.Find(id));

    public int CountConfirmed(Room room, DateRange stay) =>
        Query(() => store.CountConfirmed(room, stay));

    private T Query<T>(Func<T> query)
    {
        stats.AddDatabaseQuery();
        return query();
    }

    private void Query(Action query)
    {
        stats.AddDatabaseQuery();
        query();
    }
}
