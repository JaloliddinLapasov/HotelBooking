using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Rooms;

namespace HotelBooking.Api;

public static class HotelApi
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void Map(WebApplication app, IServiceScopeFactory scopeFactory, string openApiYaml)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("HotelBooking.Api.HotelApi");
        app.MapGet("/openapi.yaml", () => Results.Text(openApiYaml, "application/yaml"));

        app.MapGet("/stats", (AvailabilityStats stats, NotificationQueueStats notifications) =>
        {
            var availability = stats.Snapshot();
            var queue = notifications.Snapshot();
            return Results.Ok(new StatsResponse(
                availability.Searches,
                availability.DatabaseQueries,
                availability.CacheHits,
                availability.CacheMisses,
                queue.NotificationsAccepted,
                queue.NotificationsRejected,
                queue.NotificationsCompleted,
                queue.NotificationsQueued));
        });

        app.MapGet("/rooms/availability", (
            HttpRequest request,
            HttpResponse response,
            IAvailabilityCache cache,
            IReservationReader reader,
            ReadYourWritesPolicy readYourWrites,
            AvailabilityStats stats,
            CancellationToken cancellationToken) =>
        {
            if (!TryReadStay(request.Query, out var stay))
            {
                return Problem(400, "InvalidDates", "Supply valid checkIn and checkOut dates in YYYY-MM-DD format, with checkOut after checkIn.");
            }

            var limit = 20;
            if (request.Query.TryGetValue("limit", out var limitText) &&
                (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) ||
                 limit is < 1 or > 100))
            {
                return Problem(400, "InvalidRequest", "limit must be a whole number from 1 to 100.");
            }

            stats.AddSearch();
            var lookup = cache.Get(stay);
            var availableRooms = lookup.Rooms;
            if (availableRooms is null)
            {
                var read = ReadWithFallback(
                    readYourWrites.ShouldReadFromPrimary(request),
                    readFromPrimary => reader.FindFreeRooms(stay, readFromPrimary),
                    logger);
                availableRooms = read.Value;
                response.Headers["hotel-read-from"] = read.ReadFromPrimary ? "primary" : "replica";
                cache.Set(stay, lookup.Version, availableRooms);
            }

            var after = request.Query["after"].ToString();
            var page = availableRooms
                .Where(room => string.IsNullOrEmpty(after) ||
                    string.Compare(room.Number, after, StringComparison.Ordinal) > 0)
                .OrderBy(room => room.Number, StringComparer.Ordinal)
                .Take(limit + 1)
                .ToList();
            var hasNext = page.Count > limit;
            var rooms = page.Take(limit).Select(room => new RoomResponse(room.Number, room.Type)).ToArray();

            return Results.Ok(new AvailabilityResponse(
                stay.CheckIn,
                stay.CheckOut,
                rooms,
                hasNext ? rooms[^1].Number : null));
        });

        app.MapGet("/reservations/{id}", (
            string id,
            HttpRequest request,
            HttpResponse response,
            IReservationReader reader,
            ReadYourWritesPolicy readYourWrites) =>
        {
            var read = ReadWithFallback(
                readYourWrites.ShouldReadFromPrimary(request),
                readFromPrimary => reader.Find(id, readFromPrimary),
                logger);
            response.Headers["hotel-read-from"] = read.ReadFromPrimary ? "primary" : "replica";
            response.Headers.CacheControl = "no-store";
            response.Headers.Vary = "Cookie";
            return read.Value is null
                ? Problem(404, "NotFound", $"There is no reservation with id {id}.")
                : Results.Ok(read.Value);
        });

        app.MapPut("/reservations/{id}/special-request", async (
            string id,
            HttpRequest request,
            HttpResponse response,
            IServiceScopeFactory services,
            ReadYourWritesPolicy readYourWrites,
            CancellationToken cancellationToken) =>
        {
            if (!request.HasJsonContentType())
            {
                return Problem(400, "InvalidRequest", "The request body must use application/json.");
            }

            SpecialRequestRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync<SpecialRequestRequest>(JsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                return Problem(400, "InvalidRequest", "The request body must contain a specialRequest and version object.");
            }
            catch (BadHttpRequestException)
            {
                return Problem(400, "InvalidRequest", "The request body must contain a specialRequest and version object.");
            }

            if (body?.SpecialRequest is null ||
                body.SpecialRequest.Length > 500 ||
                !VersionVector.IsValid(body.Version))
            {
                return Problem(
                    400,
                    "InvalidRequest",
                    "specialRequest must be no longer than 500 characters and version must contain non-negative counters.");
            }

            using var scope = services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<ISpecialRequestStore>();
            var result = store.Update(id, body.SpecialRequest.Trim(), body.Version!);
            if (!result.Found)
            {
                return Problem(404, "NotFound", $"There is no reservation with id {id}.");
            }

            if (result.Conflict)
            {
                return Results.Json(
                    new SpecialRequestConflictResponse(
                        "VersionConflict",
                        StatusCodes.Status409Conflict,
                        "The supplied version is stale or concurrent. Reload the reservation before retrying.",
                        result.SpecialRequest,
                        result.Version),
                    statusCode: StatusCodes.Status409Conflict,
                    contentType: "application/problem+json");
            }

            readYourWrites.PinReadsToPrimary(response);
            return Results.Ok(new SpecialRequestResponse(result.SpecialRequest, result.Version));
        });

        app.MapPost("/reservations", async (
            HttpRequest request,
            HttpResponse response,
            IAvailabilityCache cache,
            ReadYourWritesPolicy readYourWrites,
            CancellationToken cancellationToken) =>
        {
            if (!request.HasJsonContentType())
            {
                return Problem(400, "InvalidRequest", "The request body must use application/json.");
            }

            ReservationRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync<ReservationRequest>(JsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                return Problem(400, "InvalidRequest", "The request body must be valid JSON with all required fields.");
            }
            catch (BadHttpRequestException)
            {
                return Problem(400, "InvalidRequest", "The request body must be valid JSON with all required fields.");
            }

            if (body is null ||
                string.IsNullOrWhiteSpace(body.GuestName) ||
                string.IsNullOrWhiteSpace(body.GuestEmail) ||
                string.IsNullOrWhiteSpace(body.Room) ||
                string.IsNullOrWhiteSpace(body.CheckIn) ||
                string.IsNullOrWhiteSpace(body.CheckOut))
            {
                return Problem(400, "InvalidRequest", "guestName, guestEmail, room, checkIn, and checkOut are required.");
            }

            if (!TryReadDate(body.CheckIn, out var checkIn) ||
                !TryReadDate(body.CheckOut, out var checkOut) ||
                checkOut <= checkIn)
            {
                return Problem(400, "InvalidDates", "checkIn and checkOut must be valid dates, and checkOut must be after checkIn.");
            }

            using var scope = scopeFactory.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<IBookingRequestScope>();
            var room = work.Rooms.FirstOrDefault(item =>
                string.Equals(item.Number, body.Room.Trim(), StringComparison.Ordinal));
            if (room is null)
            {
                return Problem(400, "UnknownRoom", $"The hotel has no room with number {body.Room.Trim()}.");
            }

            string? idempotencyKey = null;
            if (request.Headers.TryGetValue("Idempotency-Key", out var keyValues))
            {
                var keyValue = keyValues.Count == 1 ? keyValues[0] : null;
                if (keyValue is null || keyValue.Length > 200)
                {
                    return Problem(400, "InvalidRequest", "Idempotency-Key must be a single value no longer than 200 characters.");
                }

                idempotencyKey = keyValue;
            }

            var guest = new Guest(body.GuestName.Trim(), body.GuestEmail.Trim());
            var stay = new DateRange(checkIn, checkOut);
            var requestHash = CreateRequestHash(guest, room, stay);
            var execution = work.Reserve(guest, room, stay, idempotencyKey, requestHash);
            var result = execution.Result;
            if (result.Outcome is "DepositUnconfirmed" or "TransactionUnavailable")
            {
                cache.Invalidate();
            }

            return result.Outcome switch
            {
                "Accepted" => RespondToAcceptedBooking(cache, response, readYourWrites, result, execution.Replayed),
                "Unavailable" => Problem(409, "Unavailable", "The room is booked for at least one night of the stay."),
                "InvalidDates" => Problem(400, "InvalidDates", "checkOut must be after checkIn."),
                "IdempotencyKeyReused" => Problem(422, "IdempotencyKeyReused", "This key was used for a different request."),
                "DepositDeclined" => Problem(402, "DepositDeclined", "The guest does not have enough EUR balance for the booking deposit."),
                "TransactionUnavailable" => Problem(503, "TransactionUnavailable", "The booking could not be completed across the hotel and payment databases. Retry with the same Idempotency-Key."),
                "DepositUnconfirmed" => Problem(503, "DepositUnconfirmed", "The card company could not confirm the deposit. Retry with the same Idempotency-Key."),
                "RoomWithdrawn" => Problem(409, "RoomWithdrawn", "The room was withdrawn from service after the deposit; the booking was compensated."),
                _ => throw new InvalidOperationException($"Unexpected booking outcome: {result.Outcome}")
            };
        });

        app.MapDelete("/reservations/{id}", (
            string id,
            HttpResponse response,
            IAvailabilityCache cache,
            ReadYourWritesPolicy readYourWrites) =>
        {
            using var scope = scopeFactory.CreateScope();
            var work = scope.ServiceProvider.GetRequiredService<IBookingRequestScope>();

            if (!work.Bookings.Cancel(id))
            {
                return Problem(404, "NotFound", $"There is no confirmed reservation with id {id}.");
            }

            cache.Invalidate();
            readYourWrites.PinReadsToPrimary(response);
            return Results.NoContent();
        });
    }

    private static IResult RespondToAcceptedBooking(
        IAvailabilityCache cache,
        HttpResponse response,
        ReadYourWritesPolicy readYourWrites,
        BookingResult result,
        bool replayed)
    {
        if (!replayed)
        {
            cache.Invalidate();
        }

        readYourWrites.PinReadsToPrimary(response);
        return Results.Json(
            new ReservationResponse(result.ReservationId!, "Confirmed", result.NotificationFailed),
            statusCode: StatusCodes.Status201Created);
    }

    private static (T Value, bool ReadFromPrimary) ReadWithFallback<T>(
        bool readFromPrimary,
        Func<bool, T> read,
        ILogger logger)
    {
        if (readFromPrimary)
        {
            return (read(true), true);
        }

        try
        {
            return (read(false), false);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            logger.LogWarning(exception, "The replica did not answer; retrying the read on the primary.");
            return (read(true), true);
        }
    }

    private static string CreateRequestHash(Guest guest, Room room, DateRange stay)
    {
        var canonicalRequest = JsonSerializer.SerializeToUtf8Bytes(
            new[]
            {
                guest.Name,
                guest.Email,
                room.Number,
                stay.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                stay.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            },
            JsonOptions);
        return Convert.ToHexString(SHA256.HashData(canonicalRequest));
    }

    private static bool TryReadStay(IQueryCollection query, out DateRange stay)
    {
        stay = default;
        if (!TryReadDate(query["checkIn"], out var checkIn) ||
            !TryReadDate(query["checkOut"], out var checkOut) ||
            checkOut <= checkIn)
        {
            return false;
        }

        stay = new DateRange(checkIn, checkOut);
        return true;
    }

    private static bool TryReadDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(
            value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);

    private static IResult Problem(int status, string title, string detail) =>
        Results.Json(
            new ProblemResponse(title, status, detail),
            statusCode: status,
            contentType: "application/problem+json");

    private sealed record RoomResponse(string Number, string Type);
    private sealed record AvailabilityResponse(
        DateOnly CheckIn,
        DateOnly CheckOut,
        IReadOnlyList<RoomResponse> Rooms,
        string? Next);
    private sealed record ReservationRequest(
        string? GuestName,
        string? GuestEmail,
        string? Room,
        string? CheckIn,
        string? CheckOut);
    private sealed record ReservationResponse(string Id, string Status, bool NotificationFailed);
    private sealed record SpecialRequestRequest(
        string? SpecialRequest,
        Dictionary<string, int>? Version);
    private sealed record SpecialRequestResponse(
        string? SpecialRequest,
        IReadOnlyDictionary<string, int> Version);
    private sealed record SpecialRequestConflictResponse(
        string Title,
        int Status,
        string Detail,
        string? SpecialRequest,
        IReadOnlyDictionary<string, int> Version);
    private sealed record StatsResponse(
        long Searches,
        long DatabaseQueries,
        long CacheHits,
        long CacheMisses,
        long NotificationsAccepted,
        long NotificationsRejected,
        long NotificationsCompleted,
        long NotificationsQueued);
    private sealed record ProblemResponse(string Title, int Status, string Detail);
}
