namespace HotelBooking.Payments;

public interface ICardCompany
{
    ChargeStatus Charge(string requestId, string reservationId, string guestEmail, decimal amount);
    RefundStatus Refund(
        string requestId,
        string chargeRequest,
        string reservationId,
        string guestEmail,
        decimal amount);
}
