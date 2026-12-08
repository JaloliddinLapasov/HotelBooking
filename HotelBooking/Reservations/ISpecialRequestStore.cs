namespace HotelBooking.Reservations;

public interface ISpecialRequestStore
{
    SpecialRequestUpdateResult Update(
        string reservationId,
        string specialRequest,
        IReadOnlyDictionary<string, int> version);
}

public sealed record SpecialRequestUpdateResult(
    bool Found,
    bool Conflict,
    string? SpecialRequest,
    IReadOnlyDictionary<string, int> Version);
