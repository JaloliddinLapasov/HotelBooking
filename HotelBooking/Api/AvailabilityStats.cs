namespace HotelBooking.Api;

public sealed class AvailabilityStats
{
    private long _searches;
    private long _databaseQueries;
    private long _cacheHits;
    private long _cacheMisses;

    public void AddSearch() => Interlocked.Increment(ref _searches);
    public void AddDatabaseQuery() => Interlocked.Increment(ref _databaseQueries);
    public void AddCacheHit() => Interlocked.Increment(ref _cacheHits);
    public void AddCacheMiss() => Interlocked.Increment(ref _cacheMisses);

    public AvailabilityStatsSnapshot Snapshot() => new(
        Interlocked.Read(ref _searches),
        Interlocked.Read(ref _databaseQueries),
        Interlocked.Read(ref _cacheHits),
        Interlocked.Read(ref _cacheMisses));
}

public sealed record AvailabilityStatsSnapshot(
    long Searches,
    long DatabaseQueries,
    long CacheHits,
    long CacheMisses);
