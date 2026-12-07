namespace AnimalDatabase.Api.Services.Media;

public interface IImageDownloader
{
    Task<DownloadedImage> DownloadAsync(Uri source, CancellationToken cancellationToken);
}