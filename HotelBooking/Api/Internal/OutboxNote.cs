namespace HotelBooking.Api.Internal;

public sealed record OutboxNote(long Id, string Event, string ReservationId, string Payload);

public sealed record StreamDelivery(string EntryId, OutboxNote Note);
