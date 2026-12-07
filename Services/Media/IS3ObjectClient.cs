namespace AnimalDatabase.Api.Services.Media;

public interface IS3ObjectClient
{
    Task PutAsync(string key, Stream content, long contentLength, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}