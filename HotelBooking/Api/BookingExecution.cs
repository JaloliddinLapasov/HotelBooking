using HotelBooking.Reservations;

namespace HotelBooking.Api;

public sealed record BookingExecution(BookingResult Result, bool Replayed = false);
