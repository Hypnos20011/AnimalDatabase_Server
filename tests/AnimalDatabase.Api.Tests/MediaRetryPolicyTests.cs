using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaRetryPolicyTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 10)]
    [InlineData(2, 60)]
    public void Uses_exponential_minute_backoff_for_transient_failures(int attempts, int expectedMinutes)
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

        var decision = MediaRetryPolicy.Decide(attempts, 5, true, null, now);

        Assert.True(decision.Retry);
        Assert.Equal(attempts + 1, decision.Attempts);
        Assert.Equal(now.AddMinutes(expectedMinutes), decision.NextAttemptAt);
    }

    [Fact]
    public void Honors_a_retry_after_header_for_rate_limited_sources()
    {
        var now = DateTime.UtcNow;

        var decision = MediaRetryPolicy.Decide(0, 3, true, TimeSpan.FromSeconds(20), now);

        Assert.Equal(now.AddSeconds(20), decision.NextAttemptAt);
    }

    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(0, 3, false)]
    public void Permanent_failures_and_max_attempts_end_in_failed_status(int attempts, int maxAttempts,
        bool transient)
    {
        var decision = MediaRetryPolicy.Decide(attempts, maxAttempts, transient, null, DateTime.UtcNow);

        Assert.False(decision.Retry);
        Assert.Null(decision.NextAttemptAt);
        Assert.Equal(attempts + 1, decision.Attempts);
    }
}