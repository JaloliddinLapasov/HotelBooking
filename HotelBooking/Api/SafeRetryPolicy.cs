using System.Diagnostics;

namespace HotelBooking.Api;

public sealed class SafeRetryPolicy
{
    private readonly TimeSpan _deadline;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maximumDelay;
    private readonly int _maximumAttempts;
    private readonly Func<double> _nextJitter;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public SafeRetryPolicy(
        TimeSpan deadline,
        TimeSpan initialDelay,
        TimeSpan maximumDelay,
        int maximumAttempts = 5,
        Func<double>? nextJitter = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        if (deadline <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(deadline));
        }

        if (initialDelay < TimeSpan.Zero || maximumDelay < initialDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(initialDelay));
        }

        if (maximumAttempts is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAttempts), "Maximum attempts must be from 1 to 5.");
        }

        _deadline = deadline;
        _initialDelay = initialDelay;
        _maximumDelay = maximumDelay;
        _maximumAttempts = maximumAttempts;
        _nextJitter = nextJitter ?? Random.Shared.NextDouble;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<T, bool> isRetryableResult,
        Func<Exception, bool>? isRetryableException = null,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        using var deadlineCancellation = new CancellationTokenSource(_deadline);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            deadlineCancellation.Token);

        try
        {
            for (var attempt = 1; attempt <= _maximumAttempts; attempt++)
            {
                linkedCancellation.Token.ThrowIfCancellationRequested();
                T result;
                try
                {
                    result = await operation(linkedCancellation.Token);
                    linkedCancellation.Token.ThrowIfCancellationRequested();
                }
                catch (Exception exception)
                    when (attempt < _maximumAttempts &&
                        isRetryableException?.Invoke(exception) == true &&
                        !linkedCancellation.IsCancellationRequested)
                {
                    await DelayBeforeRetryAsync(attempt, started, linkedCancellation.Token);
                    continue;
                }

                if (!isRetryableResult(result) || attempt == _maximumAttempts)
                {
                    return result;
                }

                await DelayBeforeRetryAsync(attempt, started, linkedCancellation.Token);
            }
        }
        catch (OperationCanceledException exception)
            when (deadlineCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The retry deadline expired before the operation completed.", exception);
        }

        throw new InvalidOperationException("The retry policy exited without a result.");
    }

    private async Task DelayBeforeRetryAsync(
        int attempt,
        long started,
        CancellationToken cancellationToken)
    {
        var remaining = _deadline - Stopwatch.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
        {
            throw new TimeoutException("The retry deadline expired before the next attempt.");
        }

        var jitter = _nextJitter();
        if (jitter is < 0 or >= 1)
        {
            throw new InvalidOperationException("The jitter source must return a value from 0 inclusive to 1 exclusive.");
        }

        var cap = _initialDelay;
        for (var retry = 1; retry < attempt && cap < _maximumDelay; retry++)
        {
            cap = cap.Ticks > _maximumDelay.Ticks / 2
                ? _maximumDelay
                : TimeSpan.FromTicks(cap.Ticks * 2);
        }

        var jitterDelay = TimeSpan.FromTicks((long)(cap.Ticks * jitter));
        await _delayAsync(jitterDelay < remaining ? jitterDelay : remaining, cancellationToken);
    }
}
