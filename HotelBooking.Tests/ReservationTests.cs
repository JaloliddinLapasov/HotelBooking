using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Tests;

public class ReservationTests
{
    [Fact]
    public void Pending_reservations_block_overlapping_stays()
    {
        var room = new Room("R7", "Standard");
        var stay = new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14));
        var pending = new Reservation(
            "R101",
            new Guest("Maya", "maya@example.com"),
            room,
            stay,
            ReservationStatus.Pending);

        Assert.True(pending.Blocks(room, new DateRange(new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 15))));
        Assert.False(pending.Blocks(room, new DateRange(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 16))));
    }
}
