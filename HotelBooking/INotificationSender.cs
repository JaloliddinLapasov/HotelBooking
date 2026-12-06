namespace HotelBooking;

public interface INotificationSender
{
    /// <exception cref="NotificationDeliveryException">Confirmation delivery failed.</exception>
    void SendConfirmation(Reservation reservation);
}
