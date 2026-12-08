using System.Text.Json;
using HotelBooking.Api.Internal;
using HotelBooking.Notifications;

namespace HotelBooking.Tests;

public class OutboxReliabilityTests
{
    [Fact]
    public void Crash_after_publish_replays_the_note_before_marking_it_sent()
    {
        var note = CreateNote();
        var store = new MemoryOutboxStore(note);
        var broker = new MemoryStreamBroker();
        var relay = new OutboxRelay(store, broker);

        Assert.Throws<InvalidOperationException>(() =>
            relay.PassOnce(_ => throw new InvalidOperationException("simulated crash")));
        Assert.False(store.Sent);
        Assert.Equal([note], broker.Published);

        Assert.True(relay.PassOnce());

        Assert.True(store.Sent);
        Assert.Equal([note, note], broker.Published);
    }

    [Fact]
    public void Email_log_deduplicates_a_replayed_note_id()
    {
        var delivery = new StreamDelivery("1-0", CreateNote());
        var emailLog = new MemoryEmailLog();
        var sender = new MemoryNotificationSender();

        Assert.True(EmailDeliveryHandler.Handle(delivery, emailLog, sender));
        Assert.False(EmailDeliveryHandler.Handle(delivery, emailLog, sender));
        Assert.Single(sender.Sent);
    }

    private static OutboxNote CreateNote()
    {
        var payload = JsonSerializer.Serialize(
            new Confirmation("R101", "maya@example.com", "R7", new DateOnly(2028, 11, 12), new DateOnly(2028, 11, 14)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return new OutboxNote(9001, "ReservationConfirmed", "R101", payload);
    }

    private sealed class MemoryOutboxStore(OutboxNote note) : IOutboxStore
    {
        public bool Sent { get; private set; }

        public IOutboxTransaction Begin() => new Transaction(this, note);

        private sealed class Transaction(MemoryOutboxStore store, OutboxNote note) : IOutboxTransaction
        {
            private bool _markSent;

            public OutboxNote? LockNextUnsent() => store.Sent ? null : note;

            public void MarkSent(long noteId)
            {
                Assert.Equal(note.Id, noteId);
                _markSent = true;
            }

            public void Commit()
            {
                if (_markSent)
                {
                    store.Sent = true;
                }
            }

            public void Dispose()
            {
            }
        }
    }

    private sealed class MemoryStreamBroker : IRedisStreamBroker
    {
        public List<OutboxNote> Published { get; } = [];

        public void EnsureEmailGroup()
        {
        }

        public void Publish(OutboxNote note) => Published.Add(note);

        public IReadOnlyList<StreamDelivery> Read() => [];

        public void Acknowledge(StreamDelivery delivery)
        {
        }

        public void Reconnect()
        {
        }
    }

    private sealed class MemoryEmailLog : IEmailLog
    {
        private readonly HashSet<long> _handled = [];

        public bool Record(long noteId, string reservationId) => _handled.Add(noteId);
    }

    private sealed class MemoryNotificationSender : INotificationSender
    {
        public List<Confirmation> Sent { get; } = [];

        public void SendConfirmation(Confirmation confirmation) => Sent.Add(confirmation);
    }
}
