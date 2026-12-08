using System.Text.RegularExpressions;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresPreparedTransactionRecovery(
    string hotelConnectionString,
    string paymentsConnectionString,
    ILogger<PostgresPreparedTransactionRecovery> logger)
{
    private static readonly Regex GidPattern = new("^(booking|payment)-(R[0-9]+)$", RegexOptions.CultureInvariant);

    public void Recover()
    {
        var hotelGids = ReadPreparedGids(hotelConnectionString);
        var paymentGids = ReadPreparedGids(paymentsConnectionString);
        var reservationIds = hotelGids
            .Concat(paymentGids)
            .Select(gid => GidPattern.Match(gid))
            .Where(match => match.Success)
            .Select(match => match.Groups[2].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var reservationId in reservationIds)
        {
            var decision = ReadDecision(reservationId) ?? "abort";
            RecoverParticipant(
                hotelConnectionString,
                hotelGids,
                $"booking-{reservationId}",
                decision);
            RecoverParticipant(
                paymentsConnectionString,
                paymentGids,
                $"payment-{reservationId}",
                decision);
        }
    }

    private static HashSet<string> ReadPreparedGids(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT gid FROM pg_prepared_xacts WHERE database = current_database()",
            connection);
        using var reader = command.ExecuteReader();
        var gids = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            gids.Add(reader.GetString(0));
        }

        return gids;
    }

    private string? ReadDecision(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT decision FROM decisions WHERE reservation_id = @reservationId",
            connection);
        command.Parameters.AddWithValue("reservationId", reservationId);
        return command.ExecuteScalar() as string;
    }

    private void RecoverParticipant(
        string connectionString,
        HashSet<string> preparedGids,
        string gid,
        string decision)
    {
        if (!preparedGids.Contains(gid))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = new NpgsqlCommand(
                $"{(decision == "commit" ? "COMMIT" : "ROLLBACK")} PREPARED '{gid}'",
                connection);
            command.ExecuteNonQuery();
            logger.LogInformation(
                "Recovered prepared transaction {Gid} using the {Decision} decision.",
                gid,
                decision);
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not recover prepared transaction {Gid}.", gid);
            throw;
        }
    }
}
