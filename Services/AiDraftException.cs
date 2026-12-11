namespace AnimalDatabase.Api.Services;

public sealed class AiDraftException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}