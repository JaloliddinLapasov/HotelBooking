using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using HotelBooking.Notifications;
using HotelBooking.Payments;
using HotelBooking.Reservations;
using HotelBooking.Rooms;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresBookingSagaCoordinator(
    string hotelConnectionString,
    ICardCompany cardCompany,
    ILogger<PostgresBookingSagaCoordinator> logger,
    bool crashAfterChargeOnce = false,
    int slowStepMs = 0)
{
    private const decimal PricePerNightEur = 120m;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex ReservationIdPattern = new("^R[0-9]+$", RegexOptions.CultureInvariant);
    private int _crashRemaining = crashAfterChargeOnce ? 1 : 0;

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

        try
        {
            string reservationId;
            using (var connection = new NpgsqlConnection(hotelConnectionString))
            {
                connection.Open();
                using var transaction = connection.BeginTransaction();
                if (idempotencyKey is not null &&
                    !TryClaimIdempotencyKey(connection, transaction, idempotencyKey, requestHash))
                {
                    transaction.Rollback();
                    var existing = FindIdempotencyKey(idempotencyKey);
                    if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                    {
                        return new BookingExecution(new BookingResult("IdempotencyKeyReused"));
                    }

                    if (existing.ReservationId is null)
                    {
                        throw new InvalidOperationException(
                            $"Idempotency key {idempotencyKey} has no associated reservation.");
                    }

                    var replay = Advance(existing.ReservationId);
                    return replay with { Replayed = true };
                }

                if (HasOverlap(connection, transaction, room, stay))
                {
                    transaction.Rollback();
                    return new BookingExecution(new BookingResult("Unavailable"));
                }

                Thread.Sleep(slowStepMs);
                reservationId = NextReservationId(connection, transaction);
                var amount = PricePerNightEur * (stay.CheckOut.DayNumber - stay.CheckIn.DayNumber);
                InsertPendingReservation(connection, transaction, reservationId, guest, room, stay);
                InsertSagaRun(connection, transaction, reservationId, guest.Email, amount);
                CompleteIdempotencyKey(connection, transaction, idempotencyKey, reservationId);
                transaction.Commit();
            }

            return Advance(reservationId);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ExclusionViolation)
        {
            return new BookingExecution(new BookingResult("Unavailable"));
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not hold a room for the booking saga.");
            return new BookingExecution(new BookingResult("DepositUnconfirmed"));
        }
        catch (TimeoutException exception)
        {
            logger.LogError(exception, "Booking saga timed out before it could complete.");
            return new BookingExecution(new BookingResult("DepositUnconfirmed"));
        }
    }

    public BookingExecution Advance(string reservationId)
    {
        if (!ReservationIdPattern.IsMatch(reservationId))
        {
            throw new ArgumentException("Reservation IDs must use the R### format.", nameof(reservationId));
        }

        for (var transition = 0; transition < 8; transition++)
        {
            var saga = ReadSaga(reservationId);
            switch (saga.State)
            {
                case "room_reserved":
                {
                    var charge = cardCompany.Charge(
                        saga.ChargeRequest,
                        reservationId,
                        saga.GuestEmail,
                        saga.Amount);
                    if (charge == ChargeStatus.Unavailable)
                    {
                        return new BookingExecution(new BookingResult("DepositUnconfirmed", reservationId));
                    }

                    if (charge == ChargeStatus.Declined)
                    {
                        MarkDepositDeclined(reservationId);
                        continue;
                    }

                    if (Interlocked.Exchange(ref _crashRemaining, 0) == 1)
                    {
                        Console.WriteLine(
                            $"HOTEL_CRASH_AFTER_CHARGE: card charged {saga.ChargeRequest}; stopping before saga progress is saved.");
                        Console.Out.Flush();
                        Process.GetCurrentProcess().Kill();
                    }

                    MarkCharged(reservationId);
                    continue;
                }
                case "charged":
                    DecideRoomService(reservationId);
                    continue;
                case "compensating":
                {
                    var refundRequest = saga.RefundRequest
                        ?? throw new InvalidOperationException($"Saga {reservationId} has no refund request.");
                    var refund = cardCompany.Refund(
                        refundRequest,
                        saga.ChargeRequest,
                        reservationId,
                        saga.GuestEmail,
                        saga.Amount);
                    if (refund == RefundStatus.Unavailable)
                    {
                        return new BookingExecution(new BookingResult("DepositUnconfirmed", reservationId));
                    }

                    if (refund == RefundStatus.Refused)
                    {
                        MarkStuck(reservationId);
                    }
                    else
                    {
                        MarkCompensated(reservationId);
                    }

                    continue;
                }
                case "done":
                case "compensated":
                case "stuck":
                    return ResultFor(saga, reservationId);
                default:
                    throw new InvalidOperationException(
                        $"Saga {reservationId} has an unknown state {saga.State}.");
            }
        }

        logger.LogError("Booking saga {ReservationId} exceeded its transition limit.", reservationId);
        return new BookingExecution(new BookingResult("DepositUnconfirmed", reservationId));
    }

    public void RecoverIncomplete()
    {
        foreach (var reservationId in ReadIncompleteSagaIds())
        {
            try
            {
                Advance(reservationId);
            }
            catch (NpgsqlException exception)
            {
                logger.LogError(exception, "Could not recover booking saga {ReservationId}.", reservationId);
            }
        }
    }

    private void MarkDepositDeclined(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using (var reservation = new NpgsqlCommand(
            "UPDATE reservations SET status = 'Cancelled' WHERE id = @id AND status = 'Pending'",
            connection,
            transaction))
        {
            reservation.Parameters.AddWithValue("id", reservationId);
            reservation.ExecuteNonQuery();
        }

        using (var saga = new NpgsqlCommand(
            """
            UPDATE saga_runs
            SET state = 'done', outcome = 'DepositDeclined', updated_at = now()
            WHERE reservation_id = @id AND state = 'room_reserved'
            """,
            connection,
            transaction))
        {
            saga.Parameters.AddWithValue("id", reservationId);
            saga.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void MarkCharged(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            """
            UPDATE saga_runs
            SET state = 'charged', updated_at = now()
            WHERE reservation_id = @id AND state = 'room_reserved'
            """,
            connection);
        command.Parameters.AddWithValue("id", reservationId);
        command.ExecuteNonQuery();
    }

    private void DecideRoomService(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var saga = ReadSaga(connection, transaction, reservationId, forUpdate: true);
        if (saga.State != "charged")
        {
            transaction.Commit();
            return;
        }

        bool inService;
        using (var command = new NpgsqlCommand(
            """
            SELECT rooms.in_service
            FROM reservations
            JOIN rooms ON rooms.number = reservations.room
            WHERE reservations.id = @id
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", reservationId);
            var value = command.ExecuteScalar();
            inService = value is bool service
                ? service
                : throw new InvalidOperationException($"Room for saga {reservationId} was not found.");
        }

        if (inService)
        {
            using var confirm = new NpgsqlCommand(
                "UPDATE reservations SET status = 'Confirmed' WHERE id = @id AND status = 'Pending'",
                connection,
                transaction);
            confirm.Parameters.AddWithValue("id", reservationId);
            if (confirm.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException($"Pending reservation {reservationId} could not be confirmed.");
            }

            InsertOutbox(connection, transaction, saga);
            using var complete = new NpgsqlCommand(
                """
                UPDATE saga_runs
                SET state = 'done', outcome = 'Booked', updated_at = now()
                WHERE reservation_id = @id AND state = 'charged'
                """,
                connection,
                transaction);
            complete.Parameters.AddWithValue("id", reservationId);
            complete.ExecuteNonQuery();
        }
        else
        {
            using var compensate = new NpgsqlCommand(
                """
                UPDATE saga_runs
                SET state = 'compensating',
                    refund_request = @refundRequest,
                    note = 'RoomWithdrawn',
                    updated_at = now()
                WHERE reservation_id = @id AND state = 'charged'
                """,
                connection,
                transaction);
            compensate.Parameters.AddWithValue("id", reservationId);
            compensate.Parameters.AddWithValue("refundRequest", $"r-{reservationId}");
            compensate.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void MarkCompensated(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using (var reservation = new NpgsqlCommand(
            "UPDATE reservations SET status = 'Cancelled' WHERE id = @id AND status = 'Pending'",
            connection,
            transaction))
        {
            reservation.Parameters.AddWithValue("id", reservationId);
            reservation.ExecuteNonQuery();
        }

        using (var saga = new NpgsqlCommand(
            """
            UPDATE saga_runs
            SET state = 'compensated', outcome = 'RoomWithdrawn', updated_at = now()
            WHERE reservation_id = @id AND state = 'compensating'
            """,
            connection,
            transaction))
        {
            saga.Parameters.AddWithValue("id", reservationId);
            saga.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void MarkStuck(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using (var reservation = new NpgsqlCommand(
            "UPDATE reservations SET status = 'Cancelled' WHERE id = @id AND status = 'Pending'",
            connection,
            transaction))
        {
            reservation.Parameters.AddWithValue("id", reservationId);
            reservation.ExecuteNonQuery();
        }

        using (var saga = new NpgsqlCommand(
            """
            UPDATE saga_runs
            SET state = 'stuck', outcome = 'DepositUnconfirmed', updated_at = now()
            WHERE reservation_id = @id AND state = 'compensating'
            """,
            connection,
            transaction))
        {
            saga.Parameters.AddWithValue("id", reservationId);
            saga.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void InsertOutbox(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SagaSnapshot saga)
    {
        var confirmation = LoadConfirmation(connection, transaction, saga.ReservationId);
        var payload = JsonSerializer.Serialize(confirmation, JsonOptions);
        using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (event, reservation_id, payload)
            VALUES ('ReservationConfirmed', @reservationId, CAST(@payload AS jsonb))
            ON CONFLICT (reservation_id, event) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("reservationId", saga.ReservationId);
        command.Parameters.AddWithValue("payload", payload);
        command.ExecuteNonQuery();
    }

    private static Confirmation LoadConfirmation(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string reservationId)
    {
        using var command = new NpgsqlCommand(
            """
            SELECT guest_email, room, check_in, check_out
            FROM reservations
            WHERE id = @id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", reservationId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException($"Reservation {reservationId} was not found.");
        }

        return new Confirmation(
            reservationId,
            reader.GetString(0),
            reader.GetString(1),
            DateOnly.FromDateTime(reader.GetDateTime(2)),
            DateOnly.FromDateTime(reader.GetDateTime(3)));
    }

    private static bool TryClaimIdempotencyKey(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string key,
        string requestHash)
    {
        using var command = new NpgsqlCommand(
            """
            INSERT INTO idempotency_keys (key, request_hash)
            VALUES (@key, @requestHash)
            ON CONFLICT (key) DO NOTHING
            RETURNING key
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("requestHash", requestHash);
        return command.ExecuteScalar() is not null;
    }

    private (string RequestHash, string? ReservationId) FindIdempotencyKey(string key)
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

        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private static bool HasOverlap(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Room room,
        DateRange stay)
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
            connection,
            transaction);
        command.Parameters.AddWithValue("room", room.Number);
        command.Parameters.AddWithValue("checkIn", stay.CheckIn);
        command.Parameters.AddWithValue("checkOut", stay.CheckOut);
        return (bool)command.ExecuteScalar()!;
    }

    private static string NextReservationId(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        using var command = new NpgsqlCommand("SELECT 'R' || nextval('reservation_id_seq')", connection, transaction);
        return (string)command.ExecuteScalar()!;
    }

    private static void InsertPendingReservation(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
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
                (@id, @guestName, @guestEmail, @room, @checkIn, @checkOut, 'Pending')
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", reservationId);
        command.Parameters.AddWithValue("guestName", guest.Name);
        command.Parameters.AddWithValue("guestEmail", guest.Email);
        command.Parameters.AddWithValue("room", room.Number);
        command.Parameters.AddWithValue("checkIn", stay.CheckIn);
        command.Parameters.AddWithValue("checkOut", stay.CheckOut);
        command.ExecuteNonQuery();
    }

    private static void InsertSagaRun(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string reservationId,
        string guestEmail,
        decimal amount)
    {
        using var command = new NpgsqlCommand(
            """
            INSERT INTO saga_runs
                (reservation_id, state, guest_email, amount, charge_request)
            VALUES
                (@id, 'room_reserved', @guestEmail, @amount, @chargeRequest)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", reservationId);
        command.Parameters.AddWithValue("guestEmail", guestEmail);
        command.Parameters.AddWithValue("amount", amount);
        command.Parameters.AddWithValue("chargeRequest", $"c-{reservationId}");
        command.ExecuteNonQuery();
    }

    private static void CompleteIdempotencyKey(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string? key,
        string reservationId)
    {
        if (key is null)
        {
            return;
        }

        using var command = new NpgsqlCommand(
            "UPDATE idempotency_keys SET reservation_id = @reservationId WHERE key = @key",
            connection,
            transaction);
        command.Parameters.AddWithValue("reservationId", reservationId);
        command.Parameters.AddWithValue("key", key);
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException($"Idempotency key {key} was not claimed by this transaction.");
        }
    }

    private SagaSnapshot ReadSaga(string reservationId)
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        return ReadSaga(connection, null, reservationId, forUpdate: false);
    }

    private static SagaSnapshot ReadSaga(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string reservationId,
        bool forUpdate)
    {
        using var command = new NpgsqlCommand(
            $"""
            SELECT state, guest_email, amount, charge_request, refund_request, outcome
            FROM saga_runs
            WHERE reservation_id = @id
            {(forUpdate ? "FOR UPDATE" : "")}
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", reservationId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException($"Saga {reservationId} was not found.");
        }

        return new SagaSnapshot(
            reservationId,
            reader.GetString(0),
            reader.GetString(1),
            reader.GetDecimal(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5));
    }

    private IReadOnlyList<string> ReadIncompleteSagaIds()
    {
        using var connection = new NpgsqlConnection(hotelConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            """
            SELECT reservation_id
            FROM saga_runs
            WHERE state IN ('room_reserved', 'charged', 'compensating')
            ORDER BY updated_at
            LIMIT 50
            """,
            connection);
        using var reader = command.ExecuteReader();
        var reservationIds = new List<string>();
        while (reader.Read())
        {
            reservationIds.Add(reader.GetString(0));
        }

        return reservationIds;
    }

    private static BookingExecution ResultFor(SagaSnapshot saga, string reservationId) =>
        saga.Outcome switch
        {
            "Booked" => new BookingExecution(new BookingResult("Accepted", reservationId)),
            "DepositDeclined" => new BookingExecution(new BookingResult("DepositDeclined", reservationId)),
            "RoomWithdrawn" => new BookingExecution(new BookingResult("RoomWithdrawn", reservationId)),
            "DepositUnconfirmed" => new BookingExecution(new BookingResult("DepositUnconfirmed", reservationId)),
            _ => new BookingExecution(new BookingResult("DepositUnconfirmed", reservationId))
        };

    private sealed record SagaSnapshot(
        string ReservationId,
        string State,
        string GuestEmail,
        decimal Amount,
        string ChargeRequest,
        string? RefundRequest,
        string? Outcome);
}
