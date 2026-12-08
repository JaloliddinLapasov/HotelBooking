namespace HotelBooking.Reservations;

public sealed class OverlapRejectedException(string message, Exception? innerException = null)
    : Exception(message, innerException);
