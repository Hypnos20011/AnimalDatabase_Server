namespace AnimalDatabase.Api.Services.Media;

public sealed class DownloadedImage(string path, long length, Uri source) : IAsyncDisposable
{
    public string Path { get; } = path;
    public long Length { get; } = length;
    public Uri Source { get; } = source;

    public ValueTask DisposeAsync()
    {
        if (File.Exists(Path))
        {
            File.Delete(Path);
        }

        return ValueTask.CompletedTask;
    }
}