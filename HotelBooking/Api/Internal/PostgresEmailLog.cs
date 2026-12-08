using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresEmailLog(NpgsqlConnection connection, NpgsqlTransaction transaction)
    : IEmailLog
{
    public bool Record(long noteId, string reservationId)
    {
        using var command = new NpgsqlCommand(
            """
            INSERT INTO emails (note_id, reservation_id)
            VALUES (@noteId, @reservationId)
            ON CONFLICT (note_id) DO NOTHING
            RETURNING note_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("reservationId", reservationId);
        return command.ExecuteScalar() is not null;
    }
}
