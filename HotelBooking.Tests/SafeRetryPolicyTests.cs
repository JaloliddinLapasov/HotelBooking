using HotelBooking.Api;

namespace HotelBooking.Tests;

public class SafeRetryPolicyTests
{
    [Fact]
    public async Task Full_jitter_and_attempt_limit_bound_a_retry_storm()
    {
        var delays = new List<TimeSpan>();
        var calls = 0;
        var policy = new SafeRetryPolicy(
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromSeconds(1),
            maximumAttempts: 5,
            nextJitter: () => 0.5,
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(false);
            },
            isRetryableResult: result => !result);

        Assert.False(result);
        Assert.Equal(5, calls);
        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(50),
                TimeSpan.FromMilliseconds(100),
                TimeSpan.FromMilliseconds(200),
                TimeSpan.FromMilliseconds(400)
            },
            delays);
    }

    [Fact]
    public async Task Deadline_stops_before_an_additional_attempt()
    {
        var calls = 0;
        var policy = new SafeRetryPolicy(
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            nextJitter: () => 0.9);

        await Assert.ThrowsAsync<TimeoutException>(() => policy.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(false);
            },
            isRetryableResult: result => !result));

        Assert.Equal(1, calls);
    }
}
