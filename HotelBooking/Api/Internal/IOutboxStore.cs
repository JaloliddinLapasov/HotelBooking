namespace HotelBooking.Api.Internal;

public interface IOutboxStore
{
    IOutboxTransaction Begin();
}

public interface IOutboxTransaction : IDisposable
{
    OutboxNote? LockNextUnsent();
    void MarkSent(long noteId);
    void Commit();
}
