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

    private static async Task<WebApplication> StartApp()
    {
        var state = new BookingState();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<IBookingRequestScope>(_ => new InMemoryBookingRequestScope(state));

        var app = builder.Build();
        HotelApi.Map(app, app.Services.GetRequiredService<IServiceScopeFactory>(), "openapi: 3.1.0");
        await app.StartAsync();
        return app;
    }

    private sealed class BookingState
    {
        public IReadOnlyList<Room> Rooms { get; } =
        [
            new Room("R7", "Standard"),
            new Room("R8", "Deluxe")
        ];

        public InMemoryReservationStore Store { get; } = new();
        public InMemoryNotificationSender Notifications { get; } = new();
    }

    private sealed class InMemoryBookingRequestScope(BookingState state) : IBookingRequestScope
    {
        public IReadOnlyList<Room> Rooms => state.Rooms;
        public BookingService Bookings => new(Rooms, state.Store, state.Notifications);
    }

    private sealed class InMemoryNotificationSender : INotificationSender
    {
        public void SendConfirmation(Confirmation confirmation) { }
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
}
