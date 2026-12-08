using HotelBooking.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HotelBooking.Rooms.Internal;

public sealed class PostgresRoomCatalog(RoomsDbContext context) : IRoomCatalog
{
    public IReadOnlyList<Room> All() =>
        context.Rooms
            .AsNoTracking()
            .OrderBy(room => room.Number)
            .Select(room => new Room(room.Number, room.Type))
            .ToList();
}
