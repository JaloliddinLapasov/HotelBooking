using System.Globalization;
using System.Text.Json;
using HotelBooking.Reservations;
using HotelBooking.Rooms;
using StackExchange.Redis;

namespace HotelBooking.Api;

public sealed class RedisAvailabilityCache(
    IDatabase database,
    AvailabilityStats stats,
    bool enabled = true) : IAvailabilityCache
{
    private const string VersionKey = "availability:version";
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    public AvailabilityCacheLookup Get(DateRange stay)
    {
        if (!enabled)
        {
            return new AvailabilityCacheLookup("disabled", null);
        }

        var version = ReadVersion();
        var value = database.StringGet(CacheKey(version, stay));
        if (value.IsNull)
        {
            stats.AddCacheMiss();
            return new AvailabilityCacheLookup(version, null);
        }

        stats.AddCacheHit();
        var rooms = JsonSerializer.Deserialize<Room[]>(value.ToString())
            ?? throw new JsonException("The cached availability result is empty.");
        return new AvailabilityCacheLookup(version, rooms);
    }

    public void Set(DateRange stay, string version, IReadOnlyList<Room> rooms)
    {
        if (enabled)
        {
            database.StringSet(CacheKey(version, stay), JsonSerializer.Serialize(rooms), CacheLifetime);
        }
    }

    public void Invalidate()
    {
        if (enabled)
        {
            database.StringIncrement(VersionKey);
        }
    }

    private string ReadVersion()
    {
        var version = database.StringGet(VersionKey);
        return version.IsNull ? "0" : version.ToString();
    }

    private static string CacheKey(string version, DateRange stay)
    {
        var checkIn = stay.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var checkOut = stay.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"availability:{version}:{checkIn}:{checkOut}";
    }
}
