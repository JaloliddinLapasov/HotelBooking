using Npgsql;

namespace HotelBooking.Api.Internal;

internal sealed class PostgresDecisionLog(string connectionString, ILogger<PostgresDecisionLog> logger)
    : IDecisionLog
{
    public bool Write(string reservationId, string decision)
    {
        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = new NpgsqlCommand(
                """
                INSERT INTO decisions (reservation_id, decision)
                VALUES (@reservationId, @decision)
                ON CONFLICT (reservation_id) DO UPDATE
                SET decision = decisions.decision
                WHERE decisions.decision = EXCLUDED.decision
                """,
                connection);
            command.Parameters.AddWithValue("reservationId", reservationId);
            command.Parameters.AddWithValue("decision", decision);
            return command.ExecuteNonQuery() == 1;
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not persist the {Decision} decision for {ReservationId}.", decision, reservationId);
            return false;
        }
    }
}
