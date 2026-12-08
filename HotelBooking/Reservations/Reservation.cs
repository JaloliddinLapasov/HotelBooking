using System.Collections.ObjectModel;
using HotelBooking.Rooms;

namespace HotelBooking.Reservations;

public class Reservation(
    string id,
    Guest guest,
    Room room,
    DateRange stay,
    ReservationStatus status = ReservationStatus.Confirmed,
    string? specialRequest = null,
    IReadOnlyDictionary<string, int>? version = null)
{
    public string Id { get; } = id;
    public Guest Guest { get; } = guest;
    public Room Room { get; } = room;
    public DateRange Stay { get; } = stay;
    public ReservationStatus Status { get; private set; } = status;
    public string? SpecialRequest { get; private set; } = specialRequest;
    public IReadOnlyDictionary<string, int> Version { get; private set; } =
        CreateReadOnlyVersion(version);

    public bool Blocks(Room room, DateRange stay) =>
        Status is ReservationStatus.Pending or ReservationStatus.Confirmed &&
        Room == room &&
        Stay.Overlaps(stay);

    public bool Cancel()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return false;
        }

        Status = ReservationStatus.Cancelled;
        return true;
    }

    public void SetSpecialRequest(string? text, IReadOnlyDictionary<string, int> version)
    {
        SpecialRequest = text;
        Version = CreateReadOnlyVersion(version);
    }

    private static IReadOnlyDictionary<string, int> CreateReadOnlyVersion(
        IReadOnlyDictionary<string, int>? version)
    {
        var sorted = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (version is not null)
        {
            foreach (var pair in version)
            {
                sorted.Add(pair.Key, pair.Value);
            }
        }

        return new ReadOnlyDictionary<string, int>(sorted);
    }
}
