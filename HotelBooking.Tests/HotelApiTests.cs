using System.Net;
using System.Net.Http.Json;
using HotelBooking.Api;
using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HotelBooking.Tests;

public class HotelApiTests
{
    [Fact]
    public async Task Availability_uses_text_cursor_pagination()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();

        var firstPage = await client.GetFromJsonAsync<AvailabilityResponse>(
            "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14&limit=1");
        var secondPage = await client.GetFromJsonAsync<AvailabilityResponse>(
            $"/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14&limit=1&after={firstPage!.Next}");

        Assert.Equal("R7", firstPage!.Rooms.Single().Number);
        Assert.Equal("R7", firstPage.Next);
        Assert.Equal("R8", secondPage!.Rooms.Single().Number);
        Assert.Null(secondPage.Next);
    }

    [Fact]
    public async Task Booking_rejects_overlaps_and_returns_the_created_reservation()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");

        var created = await client.PostAsJsonAsync("/reservations", request);
        var response = await created.Content.ReadFromJsonAsync<ReservationResponse>();
        var conflict = await client.PostAsJsonAsync(
            "/reservations",
            request with { GuestName = "Omar", GuestEmail = "omar@example.com", CheckIn = "2026-11-13" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("R101", response!.Id);
        Assert.Equal("Confirmed", response.Status);
        Assert.False(response.NotificationFailed);
        Assert.Contains("Max-Age=5", created.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", created.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("application/problem+json", conflict.Content.Headers.ContentType!.MediaType);
        var problem = await conflict.Content.ReadFromJsonAsync<ProblemResponse>();
        Assert.Equal("Unavailable", problem!.Title);
        Assert.Equal(409, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
    }

    [Fact]
    public async Task Invalid_request_returns_problem_details()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();

        var response = await client.PostAsJsonAsync(
            "/reservations",
            new { guestName = "Maya", guestEmail = "", room = "R7", checkIn = "2026-11-12", checkOut = "2026-11-14" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>();
        Assert.Equal("InvalidRequest", problem!.Title);
        Assert.Equal(400, problem.Status);
    }

    [Fact]
    public async Task Contract_is_served_and_invalid_dates_or_room_names_are_rejected()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();

        var contract = await client.GetAsync("/openapi.yaml");
        var invalidDates = await client.GetAsync(
            "/rooms/availability?checkIn=2026-11-14&checkOut=2026-11-14");
        var unknownRoom = await client.PostAsJsonAsync(
            "/reservations",
            new ReservationRequest("Maya", "maya@example.com", "R99", "2026-11-12", "2026-11-14"));
        var invalidLimit = await client.GetAsync(
            "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14&limit=101");

        Assert.Equal(HttpStatusCode.OK, contract.StatusCode);
        Assert.Contains("openapi: 3.1.0", await contract.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, invalidDates.StatusCode);
        Assert.Equal("InvalidDates", (await invalidDates.Content.ReadFromJsonAsync<ProblemResponse>())!.Title);
        Assert.Equal(HttpStatusCode.BadRequest, unknownRoom.StatusCode);
        Assert.Equal("UnknownRoom", (await unknownRoom.Content.ReadFromJsonAsync<ProblemResponse>())!.Title);
        Assert.Equal(HttpStatusCode.BadRequest, invalidLimit.StatusCode);
        Assert.Equal("InvalidRequest", (await invalidLimit.Content.ReadFromJsonAsync<ProblemResponse>())!.Title);
    }

    [Fact]
    public async Task Cancelling_frees_the_room_and_unknown_ids_return_not_found()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");
        await client.PostAsJsonAsync("/reservations", request);

        var cancelled = await client.DeleteAsync("/reservations/R101");
        var availability = await client.GetFromJsonAsync<AvailabilityResponse>(
            "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14");
        var missing = await client.DeleteAsync("/reservations/R999");

        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Contains(availability!.Rooms, room => room.Number == "R7");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Reservation_reads_use_replica_by_default_and_primary_after_a_write_cookie()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");
        using var created = await client.PostAsJsonAsync("/reservations", request);
        var setCookie = Assert.Single(created.Headers.GetValues("Set-Cookie"));
        var cookie = setCookie.Split(';', 2)[0];
        using var pinnedRead = new HttpRequestMessage(HttpMethod.Get, "/reservations/R101");
        pinnedRead.Headers.Add("Cookie", cookie);

        using var primaryResponse = await client.SendAsync(pinnedRead);
        using var replicaRead = new HttpRequestMessage(HttpMethod.Get, "/reservations/R101");
        using var replicaResponse = await client.SendAsync(replicaRead);

        Assert.Equal(HttpStatusCode.OK, primaryResponse.StatusCode);
        Assert.Equal("primary", primaryResponse.Headers.GetValues("hotel-read-from").Single());
        Assert.Equal(HttpStatusCode.NotFound, replicaResponse.StatusCode);
        Assert.Equal("replica", replicaResponse.Headers.GetValues("hotel-read-from").Single());
        Assert.Equal(2, state.Reader.Reads.Count);
        Assert.Equal([true, false], state.Reader.Reads);
    }

    [Fact]
    public async Task Reservation_reads_fall_back_to_primary_when_the_replica_is_unavailable()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");
        using var created = await client.PostAsJsonAsync("/reservations", request);
        state.Reader.FailReplicaReads = true;

        using var response = await client.GetAsync("/reservations/R101");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("primary", response.Headers.GetValues("hotel-read-from").Single());
        Assert.Equal([false, true], state.Reader.Reads);
    }

    [Fact]
    public async Task Special_request_updates_advance_the_version_and_reject_a_stale_writer()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        await client.PostAsJsonAsync(
            "/reservations",
            new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14"));

        using var updated = await client.PutAsJsonAsync(
            "/reservations/R101/special-request",
            new { specialRequest = "quiet room", version = new Dictionary<string, int>() });
        var body = await updated.Content.ReadFromJsonAsync<SpecialRequestResponse>();
        using var stale = await client.PutAsJsonAsync(
            "/reservations/R101/special-request",
            new { specialRequest = "near elevator", version = new Dictionary<string, int>() });
        var conflict = await stale.Content.ReadFromJsonAsync<SpecialRequestConflictResponse>();
        using var missing = await client.PutAsJsonAsync(
            "/reservations/R999/special-request",
            new { specialRequest = "quiet room", version = new Dictionary<string, int>() });
        var cookie = updated.Headers.GetValues("Set-Cookie").Single().Split(';', 2)[0];
        using var readRequest = new HttpRequestMessage(HttpMethod.Get, "/reservations/R101");
        readRequest.Headers.Add("Cookie", cookie);
        using var read = await client.SendAsync(readRequest);
        var reservation = await read.Content.ReadFromJsonAsync<ReservationReadModel>();

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(1, body!.Version["test-node"]);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("VersionConflict", conflict!.Title);
        Assert.Equal("quiet room", conflict.SpecialRequest);
        Assert.Equal("quiet room", reservation!.SpecialRequest);
        Assert.Equal(1, reservation.Version!["test-node"]);
    }

    [Fact]
    public async Task Availability_cache_misses_use_the_replica_and_cache_hits_have_no_database_header()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        const string search = "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14";

        using var miss = await client.GetAsync(search);
        using var hit = await client.GetAsync(search);

        Assert.Equal("replica", miss.Headers.GetValues("hotel-read-from").Single());
        Assert.False(hit.Headers.Contains("hotel-read-from"));
        Assert.Equal([false], state.Reader.Reads);
    }

    [Fact]
    public async Task Stats_count_searches_store_calls_and_cache_hits()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        const string search = "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14";

        await client.GetAsync(search);
        await client.GetAsync(search);
        var stats = await client.GetFromJsonAsync<StatsResponse>("/stats");

        Assert.Equal(2, stats!.Searches);
        Assert.Equal(2, stats.DatabaseQueries);
        Assert.Equal(1, stats.CacheMisses);
        Assert.Equal(1, stats.CacheHits);
    }

    [Fact]
    public async Task Idempotency_key_replays_the_original_booking_without_sending_twice()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");

        using var first = await PostWithKey(client, request, "retry-1");
        var firstBody = await first.Content.ReadAsStringAsync();
        using var replay = await PostWithKey(client, request, "retry-1");
        var replayBody = await replay.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(firstBody, replayBody);
        Assert.Equal(1, state.Store.Count);
        Assert.Equal(1, state.Notifications.Sent);
    }

    [Fact]
    public async Task Reusing_an_idempotency_key_for_a_different_request_returns_422()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");

        using var first = await PostWithKey(client, request, "one-intent");
        using var mismatch = await PostWithKey(
            client,
            request with { GuestName = "Omar" },
            "one-intent");
        var problem = await mismatch.Content.ReadFromJsonAsync<ProblemResponse>();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        Assert.Equal("IdempotencyKeyReused", problem!.Title);
        Assert.Equal(422, problem.Status);
        Assert.Equal(1, state.Store.Count);
        Assert.Equal(1, state.Notifications.Sent);
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_idempotency_key_create_one_booking()
    {
        var state = new BookingState();
        await using var app = await StartApp(state, slowStepMs: 100);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");

        var responses = await Task.WhenAll(
            PostWithKey(client, request, "concurrent-retry"),
            PostWithKey(client, request, "concurrent-retry"));
        var bodies = await Task.WhenAll(responses.Select(response => response.Content.ReadAsStringAsync()));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        Assert.Equal(bodies[0], bodies[1]);
        Assert.Equal(1, state.Store.Count);
        Assert.Equal(1, state.Notifications.Sent);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Booking_and_cancellation_invalidate_cached_availability()
    {
        var state = new BookingState();
        await using var app = await StartApp(state);
        using var client = app.GetTestClient();
        const string search = "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14";
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");

        var before = await client.GetFromJsonAsync<AvailabilityResponse>(search);
        var created = await client.PostAsJsonAsync("/reservations", request);
        var afterBooking = await client.GetFromJsonAsync<AvailabilityResponse>(search);
        var cancelled = await client.DeleteAsync("/reservations/R101");
        var afterCancellation = await client.GetFromJsonAsync<AvailabilityResponse>(search);

        Assert.Contains(before!.Rooms, room => room.Number == "R7");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain(afterBooking!.Rooms, room => room.Number == "R7");
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Contains(afterCancellation!.Rooms, room => room.Number == "R7");
    }

    [Fact]
    public async Task Simultaneous_booking_requests_create_only_one_confirmed_reservation()
    {
        var state = new BookingState();
        await using var app = await StartApp(state, slowStepMs: 300);
        using var client = app.GetTestClient();
        var request = new ReservationRequest("Maya", "maya@example.com", "R7", "2026-11-12", "2026-11-14");
        var otherRequest = request with { GuestName = "Omar", GuestEmail = "omar@example.com" };

        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/reservations", request),
            client.PostAsJsonAsync("/reservations", otherRequest));

        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).OrderBy(status => (int)status));
        Assert.Equal(
            1,
            state.Store.CountConfirmed(
                state.Rooms[0],
                new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14))));
    }

    [Fact]
    public void In_memory_store_rejects_an_overlapping_save_without_a_precheck()
    {
        var state = new BookingState();
        var stay = new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14));
        state.Store.Save(new Reservation("R101", new Guest("Maya", "maya@example.com"), state.Rooms[0], stay));
        var overlapping = new Reservation(
            "R102",
            new Guest("Omar", "omar@example.com"),
            state.Rooms[0],
            new DateRange(new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 15)));

        Assert.Throws<OverlapRejectedException>(() => state.Store.Save(overlapping));
        Assert.Equal(1, state.Store.CountConfirmed(state.Rooms[0], stay));
    }

    private static async Task<WebApplication> StartApp(BookingState? state = null, int slowStepMs = 0)
    {
        state ??= new BookingState();
        var stats = new AvailabilityStats();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(stats);
        builder.Services.AddSingleton<NotificationQueueStats>();
        builder.Services.AddSingleton(new ReadYourWritesPolicy(TimeProvider.System, TimeSpan.FromSeconds(5)));
        state.Reader.Stats = stats;
        builder.Services.AddSingleton<IReservationReader>(state.Reader);
        builder.Services.AddSingleton<IAvailabilityCache>(_ => new InMemoryAvailabilityCache(stats));
        builder.Services.AddScoped<ISpecialRequestStore>(
            _ => new InMemorySpecialRequestStore(state.Store, "test-node"));
        builder.Services.AddScoped<IBookingRequestScope>(
            _ => new InMemoryBookingRequestScope(state, stats, slowStepMs));

        var app = builder.Build();
        HotelApi.Map(app, app.Services.GetRequiredService<IServiceScopeFactory>(), "openapi: 3.1.0");
        await app.StartAsync();
        return app;
    }

    private sealed class BookingState
    {
        public BookingState() => Reader = new InMemoryReservationReader(this);

        public IReadOnlyList<Room> Rooms { get; } =
        [
            new Room("R7", "Standard"),
            new Room("R8", "Deluxe")
        ];

        public InMemoryReservationStore Store { get; } = new();
        public InMemoryNotificationSender Notifications { get; } = new();
        public InMemoryReservationReader Reader { get; }
        public object IdempotencyGate { get; } = new();
        public Dictionary<string, (string RequestHash, string ReservationId)> IdempotencyKeys { get; } = [];
    }

    private sealed class InMemoryReservationReader(BookingState state) : IReservationReader
    {
        public List<bool> Reads { get; } = [];
        public bool FailReplicaReads { get; set; }
        public AvailabilityStats? Stats { get; set; }

        public ReservationReadModel? Find(string id, bool readFromPrimary)
        {
            Reads.Add(readFromPrimary);
            if (!readFromPrimary && FailReplicaReads)
            {
                throw new TimeoutException("The replica is unavailable.");
            }

            if (!readFromPrimary)
            {
                return null;
            }

            var reservation = state.Store.Find(id);
            return reservation is null
                ? null
                : new ReservationReadModel(
                    reservation.Id,
                    reservation.Guest.Name,
                    reservation.Guest.Email,
                    reservation.Room.Number,
                    reservation.Stay.CheckIn,
                    reservation.Stay.CheckOut,
                    reservation.Status.ToString(),
                    reservation.SpecialRequest,
                    reservation.Version);
        }

        public IReadOnlyList<Room> FindFreeRooms(DateRange stay, bool readFromPrimary)
        {
            Reads.Add(readFromPrimary);
            if (!readFromPrimary && FailReplicaReads)
            {
                throw new TimeoutException("The replica is unavailable.");
            }

            var available = new List<Room>();
            foreach (var room in state.Rooms)
            {
                Stats?.AddDatabaseQuery();
                if (!state.Store.HasOverlap(room, stay))
                {
                    available.Add(room);
                }
            }

            return available;
        }
    }

    private sealed class InMemorySpecialRequestStore(
        IReservationStore reservations,
        string machine) : ISpecialRequestStore
    {
        public SpecialRequestUpdateResult Update(
            string reservationId,
            string specialRequest,
            IReadOnlyDictionary<string, int> version)
        {
            var reservation = reservations.Find(reservationId);
            if (reservation is null)
            {
                return new SpecialRequestUpdateResult(
                    false,
                    false,
                    null,
                    new Dictionary<string, int>());
            }

            var relation = VersionVector.Compare(version, reservation.Version);
            if (relation is VersionVectorRelation.IsDominated or VersionVectorRelation.Concurrent)
            {
                return new SpecialRequestUpdateResult(
                    true,
                    true,
                    reservation.SpecialRequest,
                    reservation.Version);
            }

            var updatedVersion = VersionVector.Increment(version, machine);
            reservation.SetSpecialRequest(specialRequest, updatedVersion);
            return new SpecialRequestUpdateResult(
                true,
                false,
                specialRequest,
                updatedVersion);
        }
    }

    private sealed record SpecialRequestResponse(
        string? SpecialRequest,
        Dictionary<string, int> Version);

    private sealed record SpecialRequestConflictResponse(
        string Title,
        int Status,
        string Detail,
        string? SpecialRequest,
        Dictionary<string, int> Version);

    private sealed class InMemoryBookingRequestScope(
        BookingState state,
        AvailabilityStats stats,
        int slowStepMs) : IBookingRequestScope
    {
        public IReadOnlyList<Room> Rooms => state.Rooms;
        public BookingService Bookings => new(
            Rooms,
            new CountingReservationStore(state.Store, stats),
            state.Notifications,
            slowStepMs);

        public BookingExecution Reserve(
            Guest guest,
            Room room,
            DateRange stay,
            string? idempotencyKey,
            string requestHash)
        {
            if (idempotencyKey is null)
            {
                return new BookingExecution(Bookings.Reserve(guest, room, stay));
            }

            lock (state.IdempotencyGate)
            {
                if (state.IdempotencyKeys.TryGetValue(idempotencyKey, out var stored))
                {
                    return string.Equals(stored.RequestHash, requestHash, StringComparison.Ordinal)
                        ? new BookingExecution(new BookingResult("Accepted", stored.ReservationId), Replayed: true)
                        : new BookingExecution(new BookingResult("IdempotencyKeyReused"));
                }

                var result = Bookings.Reserve(guest, room, stay, deferNotification: true);
                if (result.Outcome == "Accepted" && result.ReservationId is not null)
                {
                    var reservationId = result.ReservationId;
                    result = Bookings.SendConfirmation(result);
                    state.IdempotencyKeys.Add(idempotencyKey, (requestHash, reservationId));
                }

                return new BookingExecution(result);
            }
        }
    }

    private sealed class InMemoryAvailabilityCache(AvailabilityStats stats) : IAvailabilityCache
    {
        private readonly Dictionary<(string Version, DateRange Stay), IReadOnlyList<Room>> _entries = [];
        private int _version;

        public AvailabilityCacheLookup Get(DateRange stay)
        {
            var version = _version.ToString();
            if (_entries.TryGetValue((version, stay), out var rooms))
            {
                stats.AddCacheHit();
                return new AvailabilityCacheLookup(version, rooms);
            }

            stats.AddCacheMiss();
            return new AvailabilityCacheLookup(version, null);
        }

        public void Set(DateRange stay, string version, IReadOnlyList<Room> rooms) =>
            _entries[(version, stay)] = rooms;

        public void Invalidate() => _version++;
    }

    private sealed class InMemoryNotificationSender : INotificationSender
    {
        private int _sent;

        public int Sent => Volatile.Read(ref _sent);

        public void SendConfirmation(Confirmation confirmation) => Interlocked.Increment(ref _sent);
    }

    private static Task<HttpResponseMessage> PostWithKey(
        HttpClient client,
        ReservationRequest request,
        string key)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, "/reservations")
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(message);
    }

    private sealed record ReservationRequest(
        string GuestName,
        string GuestEmail,
        string Room,
        string CheckIn,
        string CheckOut);

    private sealed record RoomResponse(string Number, string Type);
    private sealed record AvailabilityResponse(
        DateOnly CheckIn,
        DateOnly CheckOut,
        IReadOnlyList<RoomResponse> Rooms,
        string? Next);
    private sealed record ReservationResponse(string Id, string Status, bool NotificationFailed);
    private sealed record ProblemResponse(string Title, int Status, string Detail);
    private sealed record StatsResponse(
        long Searches,
        long DatabaseQueries,
        long CacheHits,
        long CacheMisses,
        long NotificationsAccepted,
        long NotificationsRejected,
        long NotificationsCompleted,
        long NotificationsQueued);
}
