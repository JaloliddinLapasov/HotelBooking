namespace HotelBooking.Notifications;

public interface INotificationSender
{
    /// <exception cref="NotificationDeliveryException">Confirmation delivery failed.</exception>
    void SendConfirmation(Confirmation confirmation);
}
