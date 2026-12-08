namespace HotelBooking.Api.Internal;

public interface IDecisionLog
{
    bool Write(string reservationId, string decision);
}
