using Npgsql;
using StackExchange.Redis;
using System.Diagnostics;

namespace HotelBooking.Api.Internal;

public sealed class PostgresOutboxRelayWorker(
    OutboxRelay relay,
    IRedisStreamBroker broker,
    ILogger<PostgresOutboxRelayWorker> logger,
    bool crashBeforeMarkOnce = false) : BackgroundService
{
    private int _crashRemaining = crashBeforeMarkOnce ? 1 : 0;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            bool published;
            try
            {
                published = relay.PassOnce(BeforeMark);
            }
            catch (Exception exception) when (exception is NpgsqlException or RedisException)
            {
                if (!failing)
                {
                    logger.LogError(exception, "Outbox relay failed; it will retry.");
                }

                failing = true;
                broker.Reconnect();
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                continue;
            }

            if (failing)
            {
                logger.LogInformation("Outbox relay recovered.");
                failing = false;
            }

            if (!published)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), stoppingToken);
            }
        }
    }

    private void BeforeMark(long noteId)
    {
        if (Interlocked.Exchange(ref _crashRemaining, 0) == 1)
        {
            Console.WriteLine($"HOTEL_CRASH_BEFORE_MARK: note {noteId} was published and not marked sent; stopping now.");
            Console.Out.Flush();
            Process.GetCurrentProcess().Kill();
        }
    }
}
