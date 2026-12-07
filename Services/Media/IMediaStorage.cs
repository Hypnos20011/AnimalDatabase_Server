namespace AnimalDatabase.Api.Services.Media;

public interface IMediaStorage
{
    string GetPublicUrl(string objectKey);

    Task WriteAsync(string objectKey, Stream content, long contentLength, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken);

    Task DeleteAsync(string objectKey, CancellationToken cancellationToken);
}