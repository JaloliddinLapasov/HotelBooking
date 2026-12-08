using HotelBooking.Rooms;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;

namespace HotelBooking.Reservations.Internal;

public sealed class PostgresReservationStore(
    ReservationsDbContext context,
    IRoomCatalog roomCatalog) : IReservationStore
{
    public int Count => context.Reservations.Count();

    public string NextReservationId =>
        $"R{context.Database.SqlQueryRaw<long>("SELECT nextval('reservation_id_seq') AS \"Value\"").Single()}";

    public bool HasOverlap(Room room, DateRange stay) =>
        context.Reservations.Any(reservation =>
            reservation.Room == room.Number &&
            reservation.Status != ReservationStatus.Cancelled.ToString() &&
            reservation.CheckIn < stay.CheckOut &&
            stay.CheckIn < reservation.CheckOut);

    public void Save(Reservation reservation)
    {
        var row = ToRow(reservation);
        context.Reservations.Add(row);
        try
        {
            context.SaveChanges();
        }
        catch (DbUpdateException exception)
            when (exception.GetBaseException() is PostgresException
            {
                SqlState: PostgresErrorCodes.ExclusionViolation
            })
        {
            context.Entry(row).State = EntityState.Detached;
            throw new OverlapRejectedException(
                "The room is already booked for part of this stay.",
                exception);
        }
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
        Status = reservation.Status.ToString(),
        SpecialRequest = reservation.SpecialRequest,
        Version = JsonSerializer.Serialize(reservation.Version)
    };

    private static Reservation ToReservation(ReservationRow row, IReadOnlyList<Room> rooms) =>
        new(
            row.Id,
            new Guest(row.GuestName, row.GuestEmail),
            rooms.SingleOrDefault(room => room.Number == row.Room)
                ?? throw new InvalidOperationException($"Room {row.Room} was not found in the Rooms catalog."),
            new DateRange(row.CheckIn, row.CheckOut),
            Enum.Parse<ReservationStatus>(row.Status),
            row.SpecialRequest,
            JsonSerializer.Deserialize<Dictionary<string, int>>(row.Version)
                ?? throw new InvalidOperationException($"Reservation {row.Id} has an invalid version vector."));
}
