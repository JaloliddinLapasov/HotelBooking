using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using Microsoft.EntityFrameworkCore;

namespace HotelBooking.Api;

public sealed class BookingRequestScope : IBookingRequestScope
{
    public BookingService Bookings { get; }
    public IReadOnlyList<Room> Rooms { get; }

    public BookingRequestScope(
        IRoomCatalog roomCatalog,
        IReservationStore reservationStore,
        INotificationSender notificationSender,
        ReservationsDbContext context,
        PostgresIdempotencyStore idempotencyStore,
        int slowStepMs = 0)
    {
        Rooms = roomCatalog.All();
        Bookings = new BookingService(Rooms, reservationStore, notificationSender, slowStepMs);
        _context = context;
        _idempotencyStore = idempotencyStore;
    }

    private readonly ReservationsDbContext _context;
    private readonly PostgresIdempotencyStore _idempotencyStore;

    public BookingExecution Reserve(
        Guest guest,
        Room room,
        DateRange stay,
        string? idempotencyKey,
        string requestHash)
    {
        if (idempotencyKey is null)
        {
            return new BookingExecution(Bookings.Reserve(guest, room, stay));
        }

        using var transaction = _context.Database.BeginTransaction();
        if (!_idempotencyStore.TryClaim(idempotencyKey, requestHash))
        {
            transaction.Rollback();
            _context.ChangeTracker.Clear();
            var stored = _idempotencyStore.Find(idempotencyKey)
                ?? throw new InvalidOperationException($"Idempotency key {idempotencyKey} disappeared after a duplicate claim.");
            if (!string.Equals(stored.RequestHash, requestHash, StringComparison.Ordinal))
            {
                return new BookingExecution(new BookingResult("IdempotencyKeyReused"));
            }

            if (stored.ReservationId is null)
            {
                throw new InvalidOperationException($"Idempotency key {idempotencyKey} has no completed reservation.");
            }

            return new BookingExecution(new BookingResult("Accepted", stored.ReservationId), Replayed: true);
        }

        var result = Bookings.Reserve(guest, room, stay, deferNotification: true);
        if (result.Outcome != "Accepted" || result.ReservationId is null)
        {
            transaction.Rollback();
            _context.ChangeTracker.Clear();
            return new BookingExecution(result);
        }

        _idempotencyStore.Complete(idempotencyKey, result.ReservationId);
        transaction.Commit();
        return new BookingExecution(Bookings.SendConfirmation(result));
    }
}
