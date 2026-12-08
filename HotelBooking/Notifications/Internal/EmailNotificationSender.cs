using HotelBooking.Notifications;

namespace HotelBooking.Notifications.Internal;

public class EmailNotificationSender : INotificationSender
{
    private readonly TimeSpan _sendDelay;
    private int _sent;

    public EmailNotificationSender(double sendSeconds = 0)
    {
        if (!double.IsFinite(sendSeconds) || sendSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sendSeconds), "Send delay must be a non-negative finite number.");
        }

        _sendDelay = TimeSpan.FromSeconds(sendSeconds);
    }

    public int Sent => Volatile.Read(ref _sent);

    public void SendConfirmation(Confirmation confirmation)
    {
        if (_sendDelay > TimeSpan.Zero)
        {
            Thread.Sleep(_sendDelay);
        }

        Interlocked.Increment(ref _sent);
    }
}
