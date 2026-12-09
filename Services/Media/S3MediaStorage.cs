namespace AnimalDatabase.Api.Services.Media;

public sealed class S3MediaStorage : IMediaStorage
{
    private readonly IS3ObjectClient _client;
    private readonly string _publicBaseUrl;

    public S3MediaStorage(IS3ObjectClient client, string publicBaseUrl)
    {
        _client = client;
        _publicBaseUrl = publicBaseUrl;
    }

    public string GetPublicUrl(string objectKey)
    {
        return MediaPublicUrlBuilder.Build(_publicBaseUrl, objectKey);
    }

    public Task WriteAsync(string objectKey, Stream content, long contentLength,
        CancellationToken cancellationToken)
    {
        return _client.PutAsync(objectKey, content, contentLength, cancellationToken);
    }

    public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken)
    {
        return _client.ExistsAsync(objectKey, cancellationToken);
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        return _client.DeleteAsync(objectKey, cancellationToken);
    }
}