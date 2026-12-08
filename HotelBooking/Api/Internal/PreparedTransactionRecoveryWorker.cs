using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PreparedTransactionRecoveryWorker(
    PostgresPreparedTransactionRecovery recovery,
    ILogger<PreparedTransactionRecoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                recovery.Recover();
            }
            catch (NpgsqlException exception)
            {
                logger.LogError(exception, "Prepared transaction recovery could not reach a database.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
