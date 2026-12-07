using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaSettingsValidator : IValidateOptions<MediaSettings>
{
    public ValidateOptionsResult Validate(string? name, MediaSettings settings)
    {
        var errors = new List<string>();
        var provider = settings.Provider ?? string.Empty;
        var isLocal = provider.Equals("Local", StringComparison.OrdinalIgnoreCase);
        var isS3 = provider.Equals("S3", StringComparison.OrdinalIgnoreCase);
        if (!isLocal && !isS3)
        {
            errors.Add("Media:Provider must be Local or S3.");
        }

        if (isLocal &&
            string.IsNullOrWhiteSpace(settings.Local.Root))
        {
            errors.Add("Media:Local:Root must not be empty when using Local storage.");
        }

        if (isS3)
        {
            if (string.IsNullOrWhiteSpace(settings.S3.Endpoint) ||
                string.IsNullOrWhiteSpace(settings.S3.Bucket) ||
                string.IsNullOrWhiteSpace(settings.S3.AccessKey) ||
                string.IsNullOrWhiteSpace(settings.S3.SecretKey))
            {
                errors.Add("Media:S3 endpoint, bucket, access key, and secret key are required when using S3 storage.");
            }

            if (!Uri.TryCreate(settings.S3.Endpoint, UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo))
            {
                errors.Add("Media:S3:Endpoint must be an absolute https URL.");
            }

            if (!Uri.TryCreate(settings.PublicBaseUrl, UriKind.Absolute, out var publicUrl) ||
                publicUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(publicUrl.UserInfo) ||
                !string.IsNullOrEmpty(publicUrl.Query) || !string.IsNullOrEmpty(publicUrl.Fragment))
            {
                errors.Add("Media:PublicBaseUrl must be an absolute https URL when using S3 storage.");
            }
        }

        if (string.IsNullOrWhiteSpace(settings.PublicBaseUrl))
        {
            errors.Add("Media:PublicBaseUrl must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(settings.TempRoot))
        {
            errors.Add("Media:TempRoot must not be empty.");
        }

        if (settings.AllowedHosts is null || settings.AllowedHosts.Length == 0 ||
            settings.AllowedHosts.Any(host => string.IsNullOrWhiteSpace(host) || host != host.Trim() ||
                                               host.Contains('*') || Uri.CheckHostName(host) != UriHostNameType.Dns))
        {
            errors.Add("Media:AllowedHosts must contain at least one host.");
        }

        if (settings.Widths is null || settings.Widths.Length == 0 ||
            settings.Widths.Any(width => width <= 0 || width > 2400) ||
            !settings.Widths.SequenceEqual(settings.Widths.Order().Distinct()))
        {
            errors.Add("Media:Widths must be positive, unique, and in ascending order.");
        }

        if (settings.Quality is < 1 or > 100 || settings.MaxDownloadBytes <= 0 || settings.MaxPixels <= 0 ||
            settings.MaxSide <= 0 || settings.DownloadTimeoutSeconds <= 0 ||
            settings.DelayBetweenDownloadsSeconds < 0 || settings.MaxAttempts <= 0)
        {
            errors.Add("Media processing limits must be positive and valid.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}