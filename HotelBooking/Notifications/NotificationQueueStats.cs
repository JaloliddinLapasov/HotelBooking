namespace HotelBooking.Notifications;

public sealed class NotificationQueueStats
{
    private long _accepted;
    private long _rejected;
    private long _completed;
    private long _queued;

    public void Accepted() => Interlocked.Increment(ref _accepted);
    public void Rejected() => Interlocked.Increment(ref _rejected);
    public void Completed() => Interlocked.Increment(ref _completed);
    public void Enqueued() => Interlocked.Increment(ref _queued);
    public void Dequeued() => Interlocked.Decrement(ref _queued);

    public NotificationQueueSnapshot Snapshot() => new(
        Interlocked.Read(ref _accepted),
        Interlocked.Read(ref _rejected),
        Interlocked.Read(ref _completed),
        Interlocked.Read(ref _queued));
}

public sealed record NotificationQueueSnapshot(
    long NotificationsAccepted,
    long NotificationsRejected,
    long NotificationsCompleted,
    long NotificationsQueued);
