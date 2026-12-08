using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresOutboxStore(string connectionString) : IOutboxStore
{
    public IOutboxTransaction Begin()
    {
        var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        return new PostgresOutboxTransaction(connection, connection.BeginTransaction());
    }

    private sealed class PostgresOutboxTransaction(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction) : IOutboxTransaction
    {
        private bool _committed;

        public OutboxNote? LockNextUnsent()
        {
            using var command = new NpgsqlCommand(
                """
                SELECT id, event, reservation_id, payload::text
                FROM outbox
                WHERE NOT sent
                ORDER BY id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """,
                connection,
                transaction);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new OutboxNote(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3))
                : null;
        }

        public void MarkSent(long noteId)
        {
            using var command = new NpgsqlCommand(
                "UPDATE outbox SET sent = true WHERE id = @noteId AND NOT sent",
                connection,
                transaction);
            command.Parameters.AddWithValue("noteId", noteId);
            if (command.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException($"Outbox note {noteId} was not marked sent.");
            }
        }

        public void Commit()
        {
            transaction.Commit();
            _committed = true;
        }

        public void Dispose()
        {
            try
            {
                if (!_committed)
                {
                    transaction.Rollback();
                }
            }
            finally
            {
                transaction.Dispose();
                connection.Dispose();
            }
        }
    }
}
