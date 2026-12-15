using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class INaturalistPhotoMetadata
{
    private static readonly Regex PhotoPathPattern = new(
        @"^/photos/(?<id>\d+)/(?<size>square|small|medium|large|original)(?<extension>\.(?:jpe?g|png))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ObservationPathPattern = new(@"^/observations/(?<id>\d+)/?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex LicenseCodePattern = new(
        @"^(?<family>cc0|cc-by(?:-sa|-nc(?:-sa)?)?)(?:-(?<version>\d+\.\d+))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryGetPhotoId(string? value, out string photoId)
    {
        photoId = string.Empty;
        if (!TryGetPhotoUri(value, out var uri))
        {
            return false;
        }

        var match = PhotoPathPattern.Match(uri.AbsolutePath);
        if (!match.Success)
        {
            return false;
        }

        photoId = match.Groups["id"].Value;
        return true;
    }

    public static bool TryGetObservationId(string? value, out string observationId)
    {
        observationId = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !(uri.Host.Equals("www.inaturalist.org", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.Equals("inaturalist.org", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var match = ObservationPathPattern.Match(uri.AbsolutePath);
        if (!match.Success)
        {
            return false;
        }

        observationId = match.Groups["id"].Value;
        return true;
    }

    public static string? ToSizedPhotoUrl(string? value, string size)
    {
        if (!TryGetPhotoUri(value, out var uri) || !PhotoPathPattern.IsMatch(uri.AbsolutePath))
        {
            return null;
        }

        var path = PhotoPathPattern.Replace(uri.AbsolutePath,
            match => $"/photos/{match.Groups["id"].Value}/{size}{match.Groups["extension"].Value}");
        return new UriBuilder(uri) { Path = path }.Uri.ToString();
    }

    public static bool TryClassifyLicenseCode(string? licenseCode, out LicenseClassificationResult classification)
    {
        classification = new LicenseClassificationResult(false, null, null, LicenseRejectionReason.Unknown);
        if (string.IsNullOrWhiteSpace(licenseCode))
        {
            return false;
        }

        var match = LicenseCodePattern.Match(licenseCode.Trim());
        if (!match.Success)
        {
            classification = LicenseCatalog.Classify(licenseCode);
            return false;
        }

        var family = match.Groups["family"].Value.ToLowerInvariant();
        var version = match.Groups["version"].Success ? match.Groups["version"].Value : "4.0";
        var name = family switch
        {
            "cc0" => "CC0",
            "cc-by" => $"CC BY {version}",
            "cc-by-sa" => $"CC BY-SA {version}",
            "cc-by-nc" => $"CC BY-NC {version}",
            "cc-by-nc-sa" => $"CC BY-NC-SA {version}",
            _ => string.Empty
        };
        classification = LicenseCatalog.Classify(name);
        return classification.Allowed;
    }

    public static string? PhotographerAttribution(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var attribution = Regex.Replace(value, @"\s+", " ").Trim();
        var noRightsMatch = Regex.Match(attribution,
            @"^no rights reserved,\s*uploaded by\s+(?<creator>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (noRightsMatch.Success)
        {
            return noRightsMatch.Groups["creator"].Value.Trim();
        }

        attribution = Regex.Replace(attribution, @"^(?:\(c\)|©)\s*", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        attribution = Regex.Replace(attribution, @",\s*(?:some|all) rights reserved\b.*$", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        return attribution.Length == 0 ? null : attribution;
    }

    public static string ObservationPageUrl(string observationId)
    {
        return $"https://www.inaturalist.org/observations/{observationId}";
    }

    private static bool TryGetPhotoUri(string? value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var candidate)
            || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort
            || !string.IsNullOrEmpty(candidate.UserInfo)
            || !(candidate.Host.Equals("static.inaturalist.org", StringComparison.OrdinalIgnoreCase)
                 || candidate.Host.Equals("inaturalist-open-data.s3.amazonaws.com",
                     StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        uri = candidate;
        return true;
    }
}