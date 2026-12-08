using System.Text.Json;
using HotelBooking.Notifications;

namespace HotelBooking.Api.Internal;

public static class EmailDeliveryHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool Handle(
        StreamDelivery delivery,
        IEmailLog emailLog,
        INotificationSender sender)
    {
        var confirmation = JsonSerializer.Deserialize<Confirmation>(delivery.Note.Payload, JsonOptions)
            ?? throw new InvalidOperationException($"Outbox note {delivery.Note.Id} has an empty email payload.");
        if (!emailLog.Record(delivery.Note.Id, delivery.Note.ReservationId))
        {
            return false;
        }

        sender.SendConfirmation(confirmation);
        return true;
    }
}
