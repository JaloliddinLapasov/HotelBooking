using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HotelBooking.Notifications.Internal;

public sealed class QueuedNotificationSender : INotificationSender, IHostedService
{
    private readonly INotificationSender _sender;
    private readonly NotificationQueueStats _stats;
    private readonly ILogger<QueuedNotificationSender> _logger;
    private readonly Channel<Confirmation> _queue;
    private Task? _worker;

    public QueuedNotificationSender(
        INotificationSender sender,
        NotificationQueueStats stats,
        ILogger<QueuedNotificationSender> logger,
        int capacity = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _sender = sender;
        _stats = stats;
        _logger = logger;
        _queue = Channel.CreateBounded<Confirmation>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _worker = Task.Run(ProcessQueueAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    public void SendConfirmation(Confirmation confirmation)
    {
        _stats.Enqueued();
        if (!_queue.Writer.TryWrite(confirmation))
        {
            _stats.Dequeued();
            _stats.Rejected();
            _logger.LogWarning(
                "Confirmation for reservation {ReservationId} was rejected because the notification queue is full.",
                confirmation.ReservationId);
            return;
        }

        _stats.Accepted();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.TryComplete();
        if (_worker is not null)
        {
            await _worker.WaitAsync(cancellationToken);
        }
    }

    private async Task ProcessQueueAsync()
    {
        await foreach (var confirmation in _queue.Reader.ReadAllAsync())
        {
            _stats.Dequeued();
            try
            {
                _sender.SendConfirmation(confirmation);
                _stats.Completed();
            }
            catch (NotificationDeliveryException exception)
            {
                _logger.LogError(
                    exception,
                    "Confirmation delivery failed for reservation {ReservationId}.",
                    confirmation.ReservationId);
            }
        }
    }
}
