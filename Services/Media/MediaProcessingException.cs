namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaProcessingException : Exception
{
    public MediaProcessingException(string message, bool transient, TimeSpan? retryAfter = null,
        Exception? innerException = null) : base(message, innerException)
    {
        Transient = transient;
        RetryAfter = retryAfter;
    }

    public bool Transient { get; }
    public TimeSpan? RetryAfter { get; }
}