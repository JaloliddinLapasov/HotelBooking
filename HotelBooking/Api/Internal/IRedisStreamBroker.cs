namespace HotelBooking.Api.Internal;

public interface IRedisStreamBroker
{
    void EnsureEmailGroup();
    void Publish(OutboxNote note);
    IReadOnlyList<StreamDelivery> Read();
    void Acknowledge(StreamDelivery delivery);
    void Reconnect();
}
