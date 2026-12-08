namespace HotelBooking.Reservations.Internal;

internal sealed class ReservationRow
{
    public string Id { get; set; } = "";
    public string GuestName { get; set; } = "";
    public string GuestEmail { get; set; } = "";
    public string Room { get; set; } = "";
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    public string Status { get; set; } = "";
    public string? SpecialRequest { get; set; }
    public string Version { get; set; } = "{}";
}
