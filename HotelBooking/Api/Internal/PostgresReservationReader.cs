using HotelBooking.Api;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using HotelBooking.Rooms.Internal;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresReservationReader : IReservationReader
{
    private readonly string _primaryConnectionString;
    private readonly string _replicaConnectionString;
    private readonly AvailabilityStats _stats;

    public PostgresReservationReader(
        string primaryConnectionString,
        string replicaConnectionString,
        AvailabilityStats stats)
    {
        _primaryConnectionString = primaryConnectionString;
        _replicaConnectionString = new NpgsqlConnectionStringBuilder(replicaConnectionString)
        {
            Timeout = 1,
            CommandTimeout = 1
        }.ConnectionString;
        _stats = stats;
    }

    public ReservationReadModel? Find(string id, bool readFromPrimary) =>
        WithStore(readFromPrimary, (store, _) =>
        {
            var reservation = store.Find(id);
            return reservation is null
                ? null
                : new ReservationReadModel(
                    reservation.Id,
                    reservation.Guest.Name,
                    reservation.Guest.Email,
                    reservation.Room.Number,
                    reservation.Stay.CheckIn,
                    reservation.Stay.CheckOut,
                    reservation.Status.ToString(),
                    reservation.SpecialRequest,
                    reservation.Version);
        });

    public IReadOnlyList<Room> FindFreeRooms(DateRange stay, bool readFromPrimary) =>
        WithStore(
            readFromPrimary,
            (store, rooms) => rooms.All()
                .Where(room => !store.HasOverlap(room, stay))
                .ToArray());

    private T WithStore<T>(
        bool readFromPrimary,
        Func<IReservationStore, IRoomCatalog, T> read)
    {
        var connectionString = readFromPrimary ? _primaryConnectionString : _replicaConnectionString;
        var roomOptions = new DbContextOptionsBuilder<RoomsDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        var reservationOptions = new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        using var roomContext = new RoomsDbContext(roomOptions);
        using var reservationContext = new ReservationsDbContext(reservationOptions);
        var roomCatalog = new PostgresRoomCatalog(roomContext);
        IReservationStore store = new CountingReservationStore(
            new PostgresReservationStore(reservationContext, roomCatalog),
            _stats);
        return read(store, roomCatalog);
    }
}
