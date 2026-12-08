using HotelBooking.Notifications;
using Npgsql;
using StackExchange.Redis;

namespace HotelBooking.Api.Internal;

public sealed class PostgresEmailServiceWorker(
    PostgresEmailService emailService,
    IRedisStreamBroker broker,
    ILogger<PostgresEmailServiceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        var ready = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            int handled;
            try
            {
                if (!ready)
                {
                    broker.EnsureEmailGroup();
                    ready = true;
                }

                handled = emailService.PassOnce();
            }
            catch (Exception exception) when (
                exception is NpgsqlException or RedisException or TimeoutException or NotificationDeliveryException)
            {
                if (!failing)
                {
                    logger.LogError(exception, "Email service failed; it will retry.");
                }

                failing = true;
                ready = false;
                broker.Reconnect();
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                continue;
            }

            if (failing)
            {
                logger.LogInformation("Email service recovered.");
                failing = false;
            }

            if (handled == 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), stoppingToken);
            }
        }
    }
}
