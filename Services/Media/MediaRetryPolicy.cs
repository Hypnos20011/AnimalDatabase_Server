namespace AnimalDatabase.Api.Services.Media;

public sealed record MediaRetryDecision(int Attempts, bool Retry, DateTime? NextAttemptAt);

public static class MediaRetryPolicy
{
    private static readonly int[] BackoffMinutes = [1, 10, 60];

    public static MediaRetryDecision Decide(int currentAttempts, int maxAttempts, bool transient,
        TimeSpan? retryAfter, DateTime now)
    {
        var attempts = currentAttempts + 1;
        var retry = transient && attempts < maxAttempts;
        if (!retry)
        {
            return new MediaRetryDecision(attempts, false, null);
        }

        var delay = retryAfter is { } retryDelay && retryDelay > TimeSpan.Zero
            ? retryDelay
            : TimeSpan.FromMinutes(BackoffMinutes[Math.Clamp(currentAttempts, 0, BackoffMinutes.Length - 1)]);
        return new MediaRetryDecision(attempts, true, now.Add(delay));
    }
}