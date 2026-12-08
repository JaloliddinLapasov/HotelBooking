using System.Globalization;
using StackExchange.Redis;

namespace HotelBooking.Api.Internal;

public sealed class RedisStreamBroker(string connectionString) : IRedisStreamBroker, IDisposable
{
    public const string StreamName = "notes";
    public const string ConsumerGroup = "email";
    public const string ConsumerName = "hotel";

    private readonly object _connectionLock = new();
    private ConnectionMultiplexer? _connection;

    public void EnsureEmailGroup()
    {
        try
        {
            Database.StreamCreateConsumerGroup(StreamName, ConsumerGroup, "0", createStream: true);
        }
        catch (RedisServerException exception)
            when (exception.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal))
        {
        }
    }

    public void Publish(OutboxNote note)
    {
        Database.StreamAdd(
            StreamName,
            [
                new NameValueEntry("note", note.Id.ToString(CultureInfo.InvariantCulture)),
                new NameValueEntry("event", note.Event),
                new NameValueEntry("reservation", note.ReservationId),
                new NameValueEntry("payload", note.Payload)
            ]);
    }

    public IReadOnlyList<StreamDelivery> Read()
    {
        var database = Database;
        var pending = Read(database, "0");
        return pending.Count > 0 ? pending : Read(database, ">");
    }

    public void Acknowledge(StreamDelivery delivery) =>
        Database.StreamAcknowledge(StreamName, ConsumerGroup, delivery.EntryId);

    public void Reconnect()
    {
        lock (_connectionLock)
        {
            _connection?.Dispose();
            _connection = null;
        }
    }

    public void Dispose() => Reconnect();

    private IDatabase Database => GetConnection().GetDatabase();

    private ConnectionMultiplexer GetConnection()
    {
        lock (_connectionLock)
        {
            if (_connection is null)
            {
                var options = ConfigurationOptions.Parse(connectionString);
                options.AbortOnConnectFail = false;
                options.ConnectTimeout = 2000;
                options.SyncTimeout = 2000;
                options.ConnectRetry = 0;
                options.BacklogPolicy = BacklogPolicy.FailFast;
                _connection = ConnectionMultiplexer.Connect(options);
            }

            return _connection;
        }
    }

    private static IReadOnlyList<StreamDelivery> Read(IDatabase database, RedisValue position)
    {
        var entries = database.StreamReadGroup(
            StreamName,
            ConsumerGroup,
            ConsumerName,
            position,
            count: 10);
        return entries
            .Where(entry => entry.Values.Length > 0)
            .Select(entry =>
            {
                var fields = entry.Values.ToDictionary(
                    field => field.Name.ToString(),
                    field => field.Value.ToString(),
                    StringComparer.Ordinal);
                var noteId = long.Parse(fields["note"], CultureInfo.InvariantCulture);
                return new StreamDelivery(
                    entry.Id.ToString(),
                    new OutboxNote(noteId, fields["event"], fields["reservation"], fields["payload"]));
            })
            .ToArray();
    }
}
