using HotelBooking.Payments;
using Npgsql;

namespace HotelBooking.Payments.Internal;

public sealed class PostgresCardCompany(string connectionString, ILogger<PostgresCardCompany> logger)
    : ICardCompany
{
    private static readonly string[] UnreachableStates = ["08", "57"];

    public ChargeStatus Charge(string requestId, string reservationId, string guestEmail, decimal amount)
    {
        try
        {
            return InOneTransaction((connection, transaction) =>
            {
                var claimed = ExecuteScalar(
                    connection,
                    transaction,
                    """
                    INSERT INTO charges (request_id, reservation_id, guest_email, kind, amount)
                    VALUES (@id, @reservation, @guest, 'charge', @amount)
                    ON CONFLICT (request_id) DO NOTHING
                    RETURNING request_id
                    """,
                    ("id", requestId),
                    ("reservation", reservationId),
                    ("guest", guestEmail),
                    ("amount", amount));
                if (claimed is null)
                {
                    var previous = ReadKind(connection, transaction, requestId);
                    return previous == "charge" ? ChargeStatus.Charged : ChargeStatus.Declined;
                }

                var taken = Execute(
                    connection,
                    transaction,
                    """
                    UPDATE accounts
                    SET balance = balance - @amount
                    WHERE guest_email = @guest
                      AND NOT closed
                      AND balance >= @amount
                    """,
                    ("amount", amount),
                    ("guest", guestEmail));
                if (taken == 0)
                {
                    Execute(
                        connection,
                        transaction,
                        "UPDATE charges SET kind = 'declined', amount = 0 WHERE request_id = @id",
                        ("id", requestId));
                    return ChargeStatus.Declined;
                }

                return ChargeStatus.Charged;
            });
        }
        catch (NpgsqlException exception) when (IsUnreachable(exception))
        {
            logger.LogWarning(exception, "Card company could not answer charge request {RequestId}.", requestId);
            return ChargeStatus.Unavailable;
        }
        catch (TimeoutException exception)
        {
            logger.LogWarning(exception, "Card company timed out on charge request {RequestId}.", requestId);
            return ChargeStatus.Unavailable;
        }
    }

    public RefundStatus Refund(
        string requestId,
        string chargeRequest,
        string reservationId,
        string guestEmail,
        decimal amount)
    {
        try
        {
            return InOneTransaction((connection, transaction) =>
            {
                var voided = ExecuteScalar(
                    connection,
                    transaction,
                    """
                    INSERT INTO charges (request_id, reservation_id, guest_email, kind, amount)
                    VALUES (@id, @reservation, @guest, 'void', 0)
                    ON CONFLICT (request_id) DO NOTHING
                    RETURNING request_id
                    """,
                    ("id", chargeRequest),
                    ("reservation", reservationId),
                    ("guest", guestEmail));
                if (voided is not null)
                {
                    return RefundStatus.Refunded;
                }

                if (ReadKind(connection, transaction, chargeRequest) != "charge")
                {
                    return RefundStatus.Refunded;
                }

                var claimed = ExecuteScalar(
                    connection,
                    transaction,
                    """
                    INSERT INTO charges (request_id, reservation_id, guest_email, kind, amount)
                    VALUES (@id, @reservation, @guest, 'refund', @amount)
                    ON CONFLICT (request_id) DO NOTHING
                    RETURNING request_id
                    """,
                    ("id", requestId),
                    ("reservation", reservationId),
                    ("guest", guestEmail),
                    ("amount", amount));
                if (claimed is null)
                {
                    return RefundStatus.Refunded;
                }

                if (Execute(
                    connection,
                    transaction,
                    """
                    UPDATE accounts
                    SET balance = balance + @amount
                    WHERE guest_email = @guest
                      AND NOT closed
                    """,
                    ("amount", amount),
                    ("guest", guestEmail)) == 0)
                {
                    throw new RefundRefusedException(requestId);
                }

                return RefundStatus.Refunded;
            });
        }
        catch (RefundRefusedException)
        {
            return RefundStatus.Refused;
        }
        catch (NpgsqlException exception) when (IsUnreachable(exception))
        {
            logger.LogWarning(exception, "Card company could not answer refund request {RequestId}.", requestId);
            return RefundStatus.Unavailable;
        }
        catch (TimeoutException exception)
        {
            logger.LogWarning(exception, "Card company timed out on refund request {RequestId}.", requestId);
            return RefundStatus.Unavailable;
        }
    }

    private T InOneTransaction<T>(Func<NpgsqlConnection, NpgsqlTransaction, T> work)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            Timeout = 2,
            CommandTimeout = 2
        };
        using var connection = new NpgsqlConnection(builder.ConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        try
        {
            var result = work(connection, transaction);
            transaction.Commit();
            return result;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static object? ExecuteScalar(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        return command.ExecuteScalar();
    }

    private static int Execute(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static string? ReadKind(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string requestId)
    {
        using var command = Command(
            connection,
            transaction,
            "SELECT kind FROM charges WHERE request_id = @id",
            ("id", requestId));
        return command.ExecuteScalar() as string;
    }

    private static NpgsqlCommand Command(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static bool IsUnreachable(NpgsqlException exception) =>
        exception.SqlState is null ||
        UnreachableStates.Any(state => exception.SqlState.StartsWith(state, StringComparison.Ordinal));

    private sealed class RefundRefusedException(string requestId)
        : Exception($"The card rejected refund request {requestId}.");
}
