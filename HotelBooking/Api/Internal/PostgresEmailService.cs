using HotelBooking.Notifications;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresEmailService(
    string hotelConnectionString,
    IRedisStreamBroker broker,
    INotificationSender sender)
{
    public int PassOnce()
    {
        var handled = 0;
        foreach (var delivery in broker.Read())
        {
            using var connection = new NpgsqlConnection(hotelConnectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            EmailDeliveryHandler.Handle(
                delivery,
                new PostgresEmailLog(connection, transaction),
                sender);
            transaction.Commit();
            broker.Acknowledge(delivery);
            handled++;
        }

        return handled;
    }
}
