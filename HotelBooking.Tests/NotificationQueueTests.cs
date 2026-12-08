using System.Diagnostics;
using HotelBooking.Notifications;
using HotelBooking.Notifications.Internal;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using Microsoft.Extensions.Logging.Abstractions;

namespace HotelBooking.Tests;

public class NotificationQueueTests
{
    [Fact]
    public void Synchronous_email_delay_is_part_of_the_booking_call()
    {
        var sender = new EmailNotificationSender(sendSeconds: 1);
        var service = new BookingService(
            [new Room("R7", "Standard")],
            new InMemoryReservationStore(),
            sender);
        var stopwatch = Stopwatch.StartNew();

        var result = service.Reserve(
            new Guest("Maya", "maya@example.com"),
            new Room("R7", "Standard"),
            new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14)));

        Assert.Equal("Accepted R101", result.ToString());
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(900), $"Elapsed: {stopwatch.Elapsed}.");
        Assert.Equal(1, sender.Sent);
    }

    [Fact]
    public async Task Queue_rejection_keeps_booking_accepted_and_shutdown_drains_pending_work()
    {
        var stats = new NotificationQueueStats();
        var sender = new BlockingNotificationSender();
        var queue = new QueuedNotificationSender(
            sender,
            stats,
            NullLogger<QueuedNotificationSender>.Instance,
            capacity: 1);
        await queue.StartAsync(CancellationToken.None);

        queue.SendConfirmation(ConfirmationFor("R100"));
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        queue.SendConfirmation(ConfirmationFor("R101"));

        var service = new BookingService(
            [new Room("R7", "Standard")],
            new InMemoryReservationStore(),
            queue);
        var booking = service.Reserve(
            new Guest("Maya", "maya@example.com"),
            new Room("R7", "Standard"),
            new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14)));
        var beforeDrain = stats.Snapshot();

        Assert.Equal("Accepted R101", booking.ToString());
        Assert.Equal(2, beforeDrain.NotificationsAccepted);
        Assert.Equal(1, beforeDrain.NotificationsRejected);
        Assert.Equal(0, beforeDrain.NotificationsCompleted);
        Assert.Equal(1, beforeDrain.NotificationsQueued);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var stopping = queue.StopAsync(timeout.Token);
        sender.Release.TrySetResult();
        await stopping;

        var afterDrain = stats.Snapshot();
        Assert.Equal(2, afterDrain.NotificationsCompleted);
        Assert.Equal(0, afterDrain.NotificationsQueued);
    }

    private static Confirmation ConfirmationFor(string id) =>
        new(id, "maya@example.com", "R7", new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14));

    private sealed class BlockingNotificationSender : INotificationSender
    {
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SendConfirmation(Confirmation confirmation)
        {
            Started.TrySetResult();
            Release.Task.GetAwaiter().GetResult();
        }
    }
}
