namespace HotelBooking.Api.Internal;

public sealed class OutboxRelay(IOutboxStore outbox, IRedisStreamBroker broker)
{
    public bool PassOnce(Action<long>? beforeMark = null)
    {
        using var transaction = outbox.Begin();
        var note = transaction.LockNextUnsent();
        if (note is null)
        {
            return false;
        }

        broker.Publish(note);
        beforeMark?.Invoke(note.Id);
        transaction.MarkSent(note.Id);
        transaction.Commit();
        return true;
    }
}
