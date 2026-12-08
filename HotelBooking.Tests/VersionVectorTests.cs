using HotelBooking.Reservations;

namespace HotelBooking.Tests;

public class VersionVectorTests
{
    [Fact]
    public void Compare_distinguishes_dominance_from_concurrent_updates()
    {
        IReadOnlyDictionary<string, int> current = new Dictionary<string, int>
        {
            ["A"] = 2,
            ["B"] = 1
        };
        IReadOnlyDictionary<string, int> newer = new Dictionary<string, int>
        {
            ["A"] = 2,
            ["B"] = 2
        };
        IReadOnlyDictionary<string, int> concurrent = new Dictionary<string, int>
        {
            ["A"] = 3,
            ["B"] = 0
        };

        Assert.Equal(VersionVectorRelation.Dominates, VersionVector.Compare(newer, current));
        Assert.Equal(VersionVectorRelation.Concurrent, VersionVector.Compare(concurrent, current));
        Assert.Equal(VersionVectorRelation.IsDominated, VersionVector.Compare(current, newer));
    }

    [Fact]
    public void Increment_sorts_machines_and_advances_only_the_local_counter()
    {
        IReadOnlyDictionary<string, int> current = new Dictionary<string, int>
        {
            ["B"] = 1,
            ["A"] = 3
        };

        var updated = VersionVector.Increment(current, "A");

        Assert.Equal(["A", "B"], updated.Keys);
        Assert.Equal(4, updated["A"]);
        Assert.Equal(1, updated["B"]);
    }
}
