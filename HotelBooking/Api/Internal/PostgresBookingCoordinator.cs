using System.Globalization;
using System.Text.Json;
using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Rooms;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresBookingCoordinator(
    string hotelConnectionString,
    string paymentsConnectionString,
    IDecisionLog decisions,
    ILogger<PostgresBookingCoordinator> logger,
    int slowStepMs = 0)
{
    private const decimal PricePerNightEur = 120m;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TwoPhaseCommitCoordinator _twoPhaseCommit = new(decisions);

    public BookingExecution Reserve(
        Guest guest,
        Room room,
        DateRange stay,
        string? idempotencyKey,
        string requestHash)
    {
        if (!stay.IsValid())
        {
            return new BookingExecution(new BookingResult("InvalidDates"));
        }

        using var hotelConnection = new NpgsqlConnection(hotelConnectionString);
        hotelConnection.Open();
        Execute(hotelConnection, "BEGIN");

        try
        {
            if (!TryClaimIdempotencyKey(hotelConnection, idempotencyKey, requestHash))
            {
                Execute(hotelConnection, "ROLLBACK");
                var existing = FindIdempotencyKey(idempotencyKey!);
                if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                {
                    return new BookingExecution(new BookingResult("IdempotencyKeyReused"));
                }

                if (existing.ReservationId is null)
                {
                    throw new InvalidOperationException(
                        $"Idempotency key {idempotencyKey} has no completed reservation.");
                }

                return new BookingExecution(
                    new BookingResult("Accepted", existing.ReservationId),
                    Replayed: true);
            }

            if (HasOverlap(hotelConnection, room, stay))
            {
                Execute(hotelConnection, "ROLLBACK");
                return new BookingExecution(new BookingResult("Unavailable"));
            }

            Thread.Sleep(slowStepMs);
            var reservationId = NextReservationId(hotelConnection);
            var paymentConnection = new NpgsqlConnection(paymentsConnectionString);
            paymentConnection.Open();
            Execute(paymentConnection, "BEGIN");
            var bookingParticipant = new PostgresPreparedTransactionParticipant(
                "booking",
                hotelConnectionString,
                hotelConnection,
                logger);
            var paymentParticipant = new PostgresPreparedTransactionParticipant(
                "payment",
                paymentsConnectionString,
                paymentConnection,
                logger);

            using (bookingParticipant)
            using (paymentParticipant)
            {
                var amount = PricePerNightEur * (stay.CheckOut.DayNumber - stay.CheckIn.DayNumber);
                if (!TakeDeposit(paymentConnection, reservationId, guest.Email, amount))
                {
                    paymentParticipant.Rollback($"payment-{reservationId}");
                    bookingParticipant.Rollback($"booking-{reservationId}");
                    return new BookingExecution(new BookingResult("DepositDeclined"));
                }

                try
                {
                    InsertReservation(hotelConnection, reservationId, guest, room, stay);
                    InsertOutbox(hotelConnection, reservationId, guest, room, stay);
                    CompleteIdempotencyKey(hotelConnection, idempotencyKey, reservationId);
                }
                catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ExclusionViolation)
                {
                    paymentParticipant.Rollback($"payment-{reservationId}");
                    bookingParticipant.Rollback($"booking-{reservationId}");
                    return new BookingExecution(new BookingResult("Unavailable"));
                }

                var outcome = _twoPhaseCommit.Execute(
                    reservationId,
                    [bookingParticipant, paymentParticipant]);
                return outcome switch
                {
                    TwoPhaseCommitOutcome.Committed =>
                        new BookingExecution(new BookingResult("Accepted", reservationId)),
                    TwoPhaseCommitOutcome.Aborted =>
                        new BookingExecution(new BookingResult("TransactionUnavailable")),
                    TwoPhaseCommitOutcome.Incomplete =>
                        new BookingExecution(new BookingResult("TransactionUnavailable")),
                    _ => throw new InvalidOperationException($"Unexpected 2PC outcome: {outcome}")
                };
            }
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Booking transaction failed for {GuestEmail}.", guest.Email);
            TryRollback(hotelConnection);
            return new BookingExecution(new BookingResult("TransactionUnavailable"));
        }
    }

    private static bool TryClaimIdempotencyKey(
        NpgsqlConnection connection,
        string? key,
        string requestHash)
    {
        if (key is null)
        {
            return true;
        }

        using var command = new NpgsqlCommand(
            """
            INSERT INTO idempotency_keys (key, request_hash)
            VALUES (@key, @requestHash)
            ON CONFLICT (key) DO NOTHING
            RETURNING key
            """,
            connection);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("requestHash", requestHash);
        return command.ExecuteScalar() is not null;
    }

    private StoredIdempotencyKey FindIdempotencyKey(string key)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT request_hash, reservation_id FROM idempotency_keys WHERE key = @key",
            connection);
        command.Parameters.AddWithValue("key", key);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException($"Idempotency key {key} disappeared after a duplicate claim.");
        }

        return new StoredIdempotencyKey(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private static bool HasOverlap(NpgsqlConnection connection, Room room, DateRange stay)
    {
        using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM reservations
                WHERE room = @room
                  AND status IN ('Pending', 'Confirmed')
                  AND check_in < @checkOut
                  AND @checkIn < check_out
            )
            """,
            connection);
        command.Parameters.AddWithValue("room", room.Number);
        command.Parameters.AddWithValue("checkIn", stay.CheckIn);
        command.Parameters.AddWithValue("checkOut", stay.CheckOut);
        return (bool)command.ExecuteScalar()!;
    }

    private static string NextReservationId(NpgsqlConnection connection)
    {
        using var command = new NpgsqlCommand("SELECT 'R' || nextval('reservation_id_seq')", connection);
        return (string)command.ExecuteScalar()!;
    }

    private static bool TakeDeposit(
        NpgsqlConnection connection,
        string reservationId,
        string guestEmail,
        decimal amount)
    {
        using var debit = new NpgsqlCommand(
            """
            UPDATE accounts
            SET balance = balance - @amount
            WHERE guest_email = @guestEmail
              AND balance >= @amount
            """,
            connection);
        debit.Parameters.AddWithValue("amount", amount);
        debit.Parameters.AddWithValue("guestEmail", guestEmail);
        if (debit.ExecuteNonQuery() != 1)
        {
            return false;
        }

        using var payment = new NpgsqlCommand(
            """
            INSERT INTO payments (reservation_id, guest_email, amount)
            VALUES (@reservationId, @guestEmail, @amount)
            """,
            connection);
        payment.Parameters.AddWithValue("reservationId", reservationId);
        payment.Parameters.AddWithValue("guestEmail", guestEmail);
        payment.Parameters.AddWithValue("amount", amount);
        payment.ExecuteNonQuery();
        return true;
    }

    private static void InsertReservation(
        NpgsqlConnection connection,
        string reservationId,
        Guest guest,
        Room room,
        DateRange stay)
    {
        using var command = new NpgsqlCommand(
            """
            INSERT INTO reservations
                (id, guest_name, guest_email, room, check_in, check_out, status)
            VALUES
                (@id, @guestName, @guestEmail, @room, @checkIn, @checkOut, 'Confirmed')
            """,
            connection);
        command.Parameters.AddWithValue("id", reservationId);
        command.Parameters.AddWithValue("guestName", guest.Name);
        command.Parameters.AddWithValue("guestEmail", guest.Email);
        command.Parameters.AddWithValue("room", room.Number);
        command.Parameters.AddWithValue("checkIn", stay.CheckIn);
        command.Parameters.AddWithValue("checkOut", stay.CheckOut);
        command.ExecuteNonQuery();
    }

    private static void CompleteIdempotencyKey(
        NpgsqlConnection connection,
        string? key,
        string reservationId)
    {
        if (key is null)
        {
            return;
        }

        using var command = new NpgsqlCommand(
            "UPDATE idempotency_keys SET reservation_id = @reservationId WHERE key = @key",
            connection);
        command.Parameters.AddWithValue("reservationId", reservationId);
        command.Parameters.AddWithValue("key", key);
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException($"Idempotency key {key} was not claimed by this transaction.");
        }
    }

    private static void InsertOutbox(
        NpgsqlConnection connection,
        string reservationId,
        Guest guest,
        Room room,
        DateRange stay)
    {
        var payload = JsonSerializer.Serialize(
            new Confirmation(reservationId, guest.Email, room.Number, stay.CheckIn, stay.CheckOut),
            JsonOptions);
        using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (event, reservation_id, payload)
            VALUES ('ReservationConfirmed', @reservationId, CAST(@payload AS jsonb))
            """,
            connection);
        command.Parameters.AddWithValue("reservationId", reservationId);
        command.Parameters.AddWithValue("payload", payload);
        command.ExecuteNonQuery();
    }

    private static void Execute(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private void TryRollback(NpgsqlConnection connection)
    {
        try
        {
            Execute(connection, "ROLLBACK");
        }
        catch (NpgsqlException rollbackException)
        {
            logger.LogError(rollbackException, "Could not roll back an unfinished booking transaction.");
        }
    }

    private sealed record StoredIdempotencyKey(string RequestHash, string? ReservationId);
}
