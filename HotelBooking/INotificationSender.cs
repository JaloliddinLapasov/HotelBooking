namespace HotelBooking;

// What BookingService needs: "tell the guest". How the message travels is not its business.
public interface INotificationSender
{
    void SendConfirmation(Reservation reservation);
}
