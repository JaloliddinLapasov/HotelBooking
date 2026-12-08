using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresBookingSagaRecoveryWorker(
    PostgresBookingSagaCoordinator coordinator,
    ILogger<PostgresBookingSagaRecoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                coordinator.RecoverIncomplete();
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
            {
                logger.LogError(exception, "Booking saga recovery could not reach the hotel database.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
