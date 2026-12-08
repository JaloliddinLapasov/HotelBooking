using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Api.Internal;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public sealed class BookingRequestScope : IBookingRequestScope
{
    public BookingService Bookings { get; }
    public IReadOnlyList<Room> Rooms { get; }

    public BookingRequestScope(
        IRoomCatalog roomCatalog,
        IReservationStore reservationStore,
        INotificationSender notificationSender,
        PostgresBookingCoordinator twoPhaseCoordinator,
        PostgresBookingSagaCoordinator sagaCoordinator,
        string bookingWorkflow = "saga",
        int slowStepMs = 0)
    {
        Rooms = roomCatalog.All();
        Bookings = new BookingService(Rooms, reservationStore, notificationSender, slowStepMs);
        _twoPhaseCoordinator = twoPhaseCoordinator;
        _sagaCoordinator = sagaCoordinator;
        _useTwoPhaseCommit = bookingWorkflow == "two-phase";
    }

    private readonly PostgresBookingCoordinator _twoPhaseCoordinator;
    private readonly PostgresBookingSagaCoordinator _sagaCoordinator;
    private readonly bool _useTwoPhaseCommit;

    public BookingExecution Reserve(
        Guest guest,
        Room room,
        DateRange stay,
        string? idempotencyKey,
        string requestHash)
    {
        return _useTwoPhaseCommit
            ? _twoPhaseCoordinator.Reserve(guest, room, stay, idempotencyKey, requestHash)
            : _sagaCoordinator.Reserve(guest, room, stay, idempotencyKey, requestHash);
    }
}
