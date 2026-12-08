namespace HotelBooking.Reservations.Internal;

internal sealed class IdempotencyKeyRow
{
    public string Key { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string? ReservationId { get; set; }
    public DateTime CreatedAt { get; set; }
}
