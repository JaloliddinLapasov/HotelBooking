using HotelBooking.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HotelBooking.Reservations.Internal;

public sealed class PostgresReservationStore(
    ReservationsDbContext context,
    IRoomCatalog roomCatalog) : IReservationStore
{
    public int Count => context.Reservations.Count();

    public bool HasOverlap(Room room, DateRange stay) =>
        context.Reservations.Any(reservation =>
            reservation.Room == room.Number &&
            reservation.Status == ReservationStatus.Confirmed.ToString() &&
            reservation.CheckIn < stay.CheckOut &&
            stay.CheckIn < reservation.CheckOut);

    public void Save(Reservation reservation)
    {
        context.Reservations.Add(ToRow(reservation));
        context.SaveChanges();
    }

    public void Update(Reservation reservation)
    {
        var row = context.Reservations.Find(reservation.Id)
            ?? throw new InvalidOperationException($"Reservation {reservation.Id} was not found.");
        row.Status = reservation.Status.ToString();
        context.SaveChanges();
    }

    public Reservation? Find(string id)
    {
        var row = context.Reservations.AsNoTracking().FirstOrDefault(reservation => reservation.Id == id);
        return row is null ? null : ToReservation(row, roomCatalog.All());
    }

    public int CountConfirmed(Room room, DateRange stay) =>
        context.Reservations.Count(reservation =>
            reservation.Room == room.Number &&
            reservation.Status == ReservationStatus.Confirmed.ToString() &&
            reservation.CheckIn < stay.CheckOut &&
            stay.CheckIn < reservation.CheckOut);

    private static ReservationRow ToRow(Reservation reservation) => new()
    {
        Id = reservation.Id,
        GuestName = reservation.Guest.Name,
        GuestEmail = reservation.Guest.Email,
        Room = reservation.Room.Number,
        CheckIn = reservation.Stay.CheckIn,
        CheckOut = reservation.Stay.CheckOut,
        Status = reservation.Status.ToString()
    };

    private static Reservation ToReservation(ReservationRow row, IReadOnlyList<Room> rooms) =>
        new(
            row.Id,
            new Guest(row.GuestName, row.GuestEmail),
            rooms.SingleOrDefault(room => room.Number == row.Room)
                ?? throw new InvalidOperationException($"Room {row.Room} was not found in the Rooms catalog."),
            new DateRange(row.CheckIn, row.CheckOut),
            Enum.Parse<ReservationStatus>(row.Status));
}
