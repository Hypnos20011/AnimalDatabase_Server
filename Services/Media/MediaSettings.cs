namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaSettings
{
    public const string SectionName = "Media";

    public bool WorkerEnabled { get; set; }
    public string Provider { get; set; } = "Local";
    public string PublicBaseUrl { get; set; } = "/media/";
    public string TempRoot { get; set; } = "/tmp/animaldatabase-media";
    public LocalMediaSettings Local { get; set; } = new();
    public S3MediaSettings S3 { get; set; } = new();

    public string[] AllowedHosts { get; set; } =
    [
        "upload.wikimedia.org",
        "thumb.wikimedia.org",
        "live.staticflickr.com",
        "inaturalist-open-data.s3.amazonaws.com",
        "images.rawpixel.com",
        "cdn.stocksnap.io",
        "collections.museumsvictoria.com.au",
        "ids.si.edu"
    ];

    public int[] Widths { get; set; } = [480, 960, 1600, 2400];
    public int Quality { get; set; } = 80;
    public int MaxDownloadBytes { get; set; } = 31457280;
    public int MaxPixels { get; set; } = 40000000;
    public int MaxSide { get; set; } = 12000;
    public int DownloadTimeoutSeconds { get; set; } = 30;
    public int DelayBetweenDownloadsSeconds { get; set; } = 2;
    public int MaxAttempts { get; set; } = 3;
}

public sealed class LocalMediaSettings
{
    public string Root { get; set; } = "/app/media";
}

public sealed class S3MediaSettings
{
    public string Endpoint { get; set; } = string.Empty;
    public string Bucket { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public bool ForcePathStyle { get; set; } = true;
}