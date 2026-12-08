namespace HotelBooking.Api.Internal;

public interface IEmailLog
{
    bool Record(long noteId, string reservationId);
}
