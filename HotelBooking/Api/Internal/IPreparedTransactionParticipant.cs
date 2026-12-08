namespace HotelBooking.Api.Internal;

public interface IPreparedTransactionParticipant
{
    string Name { get; }
    bool Prepare(string gid);
    bool CommitPrepared(string gid);
    bool Rollback(string gid);
}
