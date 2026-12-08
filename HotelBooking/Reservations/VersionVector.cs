namespace HotelBooking.Reservations;

public enum VersionVectorRelation
{
    Equal,
    Dominates,
    IsDominated,
    Concurrent
}

public static class VersionVector
{
    public static VersionVectorRelation Compare(
        IReadOnlyDictionary<string, int> left,
        IReadOnlyDictionary<string, int> right)
    {
        var leftIsGreater = false;
        var rightIsGreater = false;

        foreach (var machine in left.Keys.Union(right.Keys, StringComparer.Ordinal))
        {
            left.TryGetValue(machine, out var leftCounter);
            right.TryGetValue(machine, out var rightCounter);
            leftIsGreater |= leftCounter > rightCounter;
            rightIsGreater |= rightCounter > leftCounter;
        }

        return (leftIsGreater, rightIsGreater) switch
        {
            (false, false) => VersionVectorRelation.Equal,
            (true, false) => VersionVectorRelation.Dominates,
            (false, true) => VersionVectorRelation.IsDominated,
            (true, true) => VersionVectorRelation.Concurrent
        };
    }

    public static IReadOnlyDictionary<string, int> Increment(
        IReadOnlyDictionary<string, int> version,
        string machine)
    {
        var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in version)
        {
            result.Add(pair.Key, pair.Value);
        }

        result.TryGetValue(machine, out var counter);
        result[machine] = checked(counter + 1);
        return result;
    }

    public static bool IsValid(IReadOnlyDictionary<string, int>? version) =>
        version is not null &&
        version.All(pair =>
            !string.IsNullOrWhiteSpace(pair.Key) &&
            pair.Key.Length <= 64 &&
            pair.Value >= 0);
}
