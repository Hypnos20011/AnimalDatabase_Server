using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class MediaSettingsTests
{
    private readonly MediaSettingsValidator _validator = new();

    [Fact]
    public void Local_provider_does_not_require_s3_configuration()
    {
        var settings = new MediaSettings();

        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Fact]
    public void Default_allowed_hosts_include_exact_openverse_file_hosts()
    {
        var settings = new MediaSettings();

        Assert.Equal(
        [
            "upload.wikimedia.org",
            "thumb.wikimedia.org",
            "live.staticflickr.com",
            "inaturalist-open-data.s3.amazonaws.com",
            "images.rawpixel.com",
            "cdn.stocksnap.io",
            "collections.museumsvictoria.com.au",
            "ids.si.edu"
        ], settings.AllowedHosts);
        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Theory]
    [InlineData("", "bucket", "access", "sentinel-value", "https://photos.example.com/")]
    [InlineData("https://s3.example.com", "", "access", "sentinel-value", "https://photos.example.com/")]
    [InlineData("https://s3.example.com", "bucket", "access", "sentinel-value", "/media/")]
    public void S3_provider_rejects_missing_credentials_bucket_or_public_https_url(
        string endpoint, string bucket, string accessKey, string secretKey, string publicBaseUrl)
    {
        var settings = new MediaSettings
        {
            Provider = "S3",
            PublicBaseUrl = publicBaseUrl,
            S3 = new S3MediaSettings
            {
                Endpoint = endpoint,
                Bucket = bucket,
                AccessKey = accessKey,
                SecretKey = secretKey
            }
        };

        var result = _validator.Validate(null, settings);

        Assert.False(result.Succeeded);
        Assert.DoesNotContain("sentinel-value", string.Join(' ', result.Failures ?? []), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_invalid_provider_and_wildcard_download_hosts()
    {
        var settings = new MediaSettings
        {
            Provider = "remote",
            AllowedHosts = ["*.wikimedia.org"]
        };

        Assert.False(_validator.Validate(null, settings).Succeeded);
    }
}