namespace AnimalDatabase.Api.Services.Media;

public sealed class LocalMediaStorage : IMediaStorage
{
    private readonly string _publicBaseUrl;
    private readonly string _root;

    public LocalMediaStorage(MediaSettings settings)
    {
        _root = Path.GetFullPath(settings.Local.Root);
        _publicBaseUrl = settings.PublicBaseUrl;
    }

    public string GetPublicUrl(string objectKey)
    {
        return MediaPublicUrlBuilder.Build(_publicBaseUrl, objectKey);
    }

    public async Task WriteAsync(string objectKey, Stream content, long contentLength,
        CancellationToken cancellationToken)
    {
        var destination = ResolvePath(objectKey);
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await content.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, destination, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(File.Exists(ResolvePath(objectKey)));
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolvePath(objectKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string ResolvePath(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey) || objectKey.Contains('\\') ||
            objectKey.Split('/').Any(part => part is "" or "." or ".."))
        {
            throw new ArgumentException("Invalid media object key.", nameof(objectKey));
        }

        var path = Path.GetFullPath(Path.Combine(_root, objectKey.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid media object key.", nameof(objectKey));
        }

        return path;
    }
}