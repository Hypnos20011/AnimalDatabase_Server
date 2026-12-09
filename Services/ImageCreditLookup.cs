using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Services;

public interface IImageCreditLookup
{
    Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default);

    Task PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        CancellationToken cancellationToken = default);

    Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default);
}

public sealed class ImageCreditLookupException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed partial class ImageCreditLookup : IImageCreditLookup
{
    public const string NoDerivativesMessage =
        "This image does not allow changes (ND licence). The site crops photos and adds text, so it cannot be used.";

    private static readonly string[] OpenverseSlugs = ["by", "by-sa", "by-nc", "by-nc-sa", "cc0", "pdm"];
    private readonly HashSet<string> _allowedHosts;
    private readonly HttpClient _client;

    public ImageCreditLookup(HttpClient client, MediaSettings settings)
    {
        _client = client;
        _allowedHosts = new HashSet<string>(settings.AllowedHosts ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public async Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default)
    {
        if (TryGetOpenverseId(input, out var id))
        {
            return await LookupOpenverseAsync(id, cancellationToken);
        }

        if (TryGetWikimediaUri(input, out _))
        {
            return await LookupWikimediaAsync(input, false, cancellationToken)
                   ?? throw new ImageCreditLookupException(StatusCodes.Status404NotFound,
                       "Couldn't find licence information for that image.");
        }

        throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
            "Paste a Wikimedia file link or an Openverse image link.");
    }

    public async Task PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        CancellationToken cancellationToken = default)
    {
        foreach (var image in images)
        {
            if (TryGetOpenverseId(image.Url, out var id))
            {
                try
                {
                    ApplyCredit(image, await LookupOpenverseAsync(id, cancellationToken));
                }
                catch (ImageCreditLookupException exception) when
                    (exception.StatusCode == StatusCodes.Status404NotFound)
                {
                    throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                        "Couldn't find that Openverse image.");
                }
            }
            else if (IsOpenverseHost(image.Url))
            {
                throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                    "Paste a Wikimedia file link or an Openverse image link.");
            }

            if (TryGetWikimediaUri(image.Url, out _))
            {
                image.Url = NormalizeWikimediaUrl(image.Url);
                if (HasMissingCredit(image))
                {
                    try
                    {
                        var credit = await LookupWikimediaAsync(image.Url, false, cancellationToken);
                        if (credit is not null)
                        {
                            ApplyCredit(image, credit);
                        }
                    }
                    catch (ImageCreditLookupException exception) when (exception.StatusCode !=
                                                                       StatusCodes.Status400BadRequest)
                    {
                    }
                    catch (JsonException)
                    {
                    }
                    catch (IOException)
                    {
                    }
                }
            }

            image.SourcePageUrl = NormalizeHttpUrl(image.SourcePageUrl, 500);
            image.LicenseUrl = NormalizeHttpUrl(image.LicenseUrl, 500);
        }
    }

    public async Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetWikimediaUri(fileUrl, out var fileUri))
        {
            return null;
        }

        var fileName = WikipediaImporter.FileNameFromUrl(fileUri.AbsolutePath);
        if (fileName is null)
        {
            return null;
        }

        var title = "File:" + WikipediaImporter.FileKey(fileName);
        var query = "action=query&titles=" + Uri.EscapeDataString(title) +
                    "&prop=imageinfo&iiprop=url%7Cextmetadata" +
                    "&iiextmetadatafilter=Artist%7CLicenseShortName%7CLicenseUrl" +
                    "&iiextmetadatalanguage=en&format=json&formatversion=2";
        using var response = await SendAsync(
            new Uri("https://commons.wikimedia.org/w/api.php?" + query), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            throw CreateHttpException(response.StatusCode, "Wikimedia Commons");
        }

        using var document = await ReadJsonAsync(response, "Wikimedia Commons", cancellationToken);
        if (!document.RootElement.TryGetProperty("query", out var queryElement)
            || !queryElement.TryGetProperty("pages", out var pages)
            || pages.ValueKind != JsonValueKind.Array
            || pages.GetArrayLength() == 0
            || !pages[0].TryGetProperty("imageinfo", out var imageInfo)
            || imageInfo.ValueKind != JsonValueKind.Array
            || imageInfo.GetArrayLength() == 0
            || !imageInfo[0].TryGetProperty("extmetadata", out var metadata))
        {
            return null;
        }

        var commonsCredit = CreateCommonsCredit(fileUrl,
            WikipediaImporter.MetaValue(metadata, "Artist"),
            GetString(imageInfo[0], "descriptionurl"),
            WikipediaImporter.MetaValue(metadata, "LicenseShortName"),
            WikipediaImporter.MetaValue(metadata, "LicenseUrl"));
        if (!allowNoDerivatives && IsNoDerivatives(commonsCredit.LicenseName))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, NoDerivativesMessage);
        }

        return commonsCredit;
    }

    public static ImageCredit CreateCommonsCredit(string url, string? attribution, string? sourcePageUrl,
        string? licenseName, string? licenseUrl)
    {
        var normalizedLicenseName = NormalizeText(licenseName, 80);
        var normalizedAttribution = NormalizeText(attribution, 500);
        if (normalizedAttribution is not null && normalizedLicenseName is not null)
        {
            normalizedAttribution = StripLicenseSuffix(normalizedAttribution, normalizedLicenseName);
        }

        return new ImageCredit
        {
            Url = NormalizeWikimediaUrl(url),
            Attribution = normalizedAttribution,
            SourcePageUrl = NormalizeSourcePageUrl(sourcePageUrl),
            LicenseName = normalizedLicenseName,
            LicenseUrl = NormalizeHttpUrl(licenseUrl, 500)
        };
    }

    public static bool TryGetOpenverseId(string? input, out string id)
    {
        id = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var candidate = input.Trim();
        if (OpenverseUuid().IsMatch(candidate))
        {
            id = candidate.ToLowerInvariant();
            return true;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !(uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
                 || uri.Host.Equals("www.openverse.org", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var match = OpenversePath().Match(uri.AbsolutePath);
        if (!match.Success)
        {
            return false;
        }

        id = match.Groups["id"].Value.ToLowerInvariant();
        return true;
    }

    public static bool IsOpenverseHost(string input)
    {
        return Uri.TryCreate(input, UriKind.Absolute, out var uri)
               && (uri.Host.Equals("openverse.org", StringComparison.OrdinalIgnoreCase)
                   || uri.Host.Equals("www.openverse.org", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsWikimediaFileUrl(string value)
    {
        return TryGetWikimediaUri(value, out _);
    }

    public static string? MapOpenverseLicense(string? slug, string? version)
    {
        if (slug is null || !OpenverseSlugs.Contains(slug, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var displayName = slug.ToLowerInvariant() switch
        {
            "cc0" => "CC0",
            "pdm" => "Public domain",
            _ => "CC " + slug.ToUpperInvariant() +
                 (string.IsNullOrWhiteSpace(version) ? string.Empty : " " + version.Trim())
        };
        return NormalizeText(displayName, 80);
    }

    public static bool IsNoDerivatives(string? licenseName)
    {
        return licenseName is not null &&
               (licenseName.Contains("ND", StringComparison.OrdinalIgnoreCase)
                || licenseName.Contains("NoDeriv", StringComparison.OrdinalIgnoreCase));
    }

    public static string? CleanAttribution(string? attribution, string? licenseName)
    {
        if (attribution is null)
        {
            return null;
        }

        var clean = attribution;
        if (Regex.IsMatch(clean, "<[^>]+>"))
        {
            clean = WebUtility.HtmlDecode(Regex.Replace(clean, "<[^>]+>", " "));
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
        }

        return licenseName is null ? clean : StripLicenseSuffix(clean, licenseName);
    }

    private async Task<ImageCredit> LookupOpenverseAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            OpenverseUri($"v1/images/{id}/"), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new ImageCreditLookupException(StatusCodes.Status404NotFound, "Couldn't find that Openverse image.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw CreateHttpException(response.StatusCode, "Openverse");
        }

        using var document = await ReadJsonAsync(response, "Openverse", cancellationToken);
        var root = document.RootElement;
        var slug = GetString(root, "license");
        if (string.Equals(slug, "by-nd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(slug, "by-nc-nd", StringComparison.OrdinalIgnoreCase))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest, NoDerivativesMessage);
        }

        var licenseName = MapOpenverseLicense(slug, GetString(root, "license_version"));
        if (licenseName is null)
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                $"This licence ({slug ?? "unknown"}) is not supported.");
        }

        var directUrl = NormalizeHttpUrl(GetString(root, "url"), 500);
        if (directUrl is null || !Uri.TryCreate(directUrl, UriKind.Absolute, out var fileUri))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                "The Openverse image did not include a valid https image link.");
        }

        ValidateAllowedOpenverseHost(fileUri);
        var url = fileUri.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                  || fileUri.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase)
            ? NormalizeWikimediaUrl(StripTrackingParameters(directUrl))
            : directUrl;
        var fallback = new ImageCredit
        {
            Url = url,
            Attribution = NormalizeText(GetString(root, "creator"), 500),
            SourcePageUrl = NormalizeHttpUrl(GetString(root, "foreign_landing_url"), 500),
            LicenseName = licenseName,
            LicenseUrl = NormalizeHttpUrl(GetString(root, "license_url"), 500)
        };

        if (!TryGetWikimediaUri(url, out _))
        {
            return fallback;
        }

        try
        {
            var commonsCredit = await LookupWikimediaAsync(url, false, cancellationToken);
            return commonsCredit is null ? fallback : MergeMissing(commonsCredit, fallback);
        }
        catch (ImageCreditLookupException exception) when (exception.StatusCode != StatusCodes.Status400BadRequest)
        {
            return fallback;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        try
        {
            response = await _client.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service took too long to answer.");
        }
        catch (HttpRequestException)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service could not be reached.");
        }

        if ((int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                "The image credit service returned an unsupported redirect.");
        }

        return response;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, string serviceName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            throw new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} returned invalid image credit data.");
        }
    }

    private Uri OpenverseUri(string path)
    {
        return new Uri(_client.BaseAddress ?? new Uri("https://api.openverse.org/"), path);
    }

    private void ValidateAllowedOpenverseHost(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)
            || IPAddress.TryParse(uri.Host, out _) || !_allowedHosts.Contains(uri.Host))
        {
            throw new ImageCreditLookupException(StatusCodes.Status400BadRequest,
                $"The image host '{uri.Host}' is not allowed for self-hosting. It can be added to Media:AllowedHosts.");
        }
    }

    private static ImageCredit MergeMissing(ImageCredit source, ImageCredit fallback)
    {
        return new ImageCredit
        {
            Url = source.Url,
            Attribution = FirstNonEmpty(source.Attribution, fallback.Attribution),
            SourcePageUrl = FirstNonEmpty(source.SourcePageUrl, fallback.SourcePageUrl),
            LicenseName = FirstNonEmpty(source.LicenseName, fallback.LicenseName),
            LicenseUrl = FirstNonEmpty(source.LicenseUrl, fallback.LicenseUrl)
        };
    }

    private static string? FirstNonEmpty(string? primary, string? fallback)
    {
        return string.IsNullOrWhiteSpace(primary) ? fallback : primary;
    }

    private static void ApplyCredit(CreateAnimalImageRequest image, ImageCredit credit)
    {
        image.Url = credit.Url;
        image.Attribution = FirstNonEmpty(image.Attribution, credit.Attribution);
        image.SourcePageUrl = FirstNonEmpty(image.SourcePageUrl, credit.SourcePageUrl);
        image.LicenseName = FirstNonEmpty(image.LicenseName, credit.LicenseName);
        image.LicenseUrl = FirstNonEmpty(image.LicenseUrl, credit.LicenseUrl);
    }

    private static bool HasMissingCredit(CreateAnimalImageRequest image)
    {
        return string.IsNullOrWhiteSpace(image.Attribution)
               || string.IsNullOrWhiteSpace(image.SourcePageUrl)
               || string.IsNullOrWhiteSpace(image.LicenseName)
               || string.IsNullOrWhiteSpace(image.LicenseUrl);
    }

    private static bool TryGetWikimediaUri(string value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            && parsed.Scheme == Uri.UriSchemeHttps
            && parsed.IsDefaultPort
            && string.IsNullOrEmpty(parsed.UserInfo)
            && (parsed.Host.Equals("upload.wikimedia.org", StringComparison.OrdinalIgnoreCase)
                || parsed.Host.Equals("thumb.wikimedia.org", StringComparison.OrdinalIgnoreCase)))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static string NormalizeWikimediaUrl(string url)
    {
        return WikimediaUrl.Normalize(StripTrackingParameters(url));
    }

    private static string StripTrackingParameters(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
        {
            return url;
        }

        var query = uri.Query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(item => !Uri.UnescapeDataString(item.Split('=', 2)[0])
                .StartsWith("utm_", StringComparison.OrdinalIgnoreCase));
        var builder = new UriBuilder(uri) { Query = string.Join('&', query) };
        return builder.Uri.ToString();
    }

    private static string? NormalizeSourcePageUrl(string? value)
    {
        var normalized = NormalizeHttpUrl(value, 500);
        if (normalized is null)
        {
            return null;
        }

        return Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Path)
            : null;
    }

    private static string? NormalizeHttpUrl(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp)
        {
            normalized = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.ToString();
        }

        return normalized.Length <= maxLength
               && Uri.TryCreate(normalized, UriKind.Absolute, out uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && string.IsNullOrEmpty(uri.UserInfo)
            ? normalized
            : null;
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        if (value is null)
        {
            return null;
        }

        var normalized = Regex.Replace(value, @"\s+", " ").Trim();
        return normalized.Length == 0 ? null : normalized[..Math.Min(normalized.Length, maxLength)];
    }

    private static string StripLicenseSuffix(string attribution, string licenseName)
    {
        foreach (var separator in new[] { " / ", ", " })
        {
            var suffix = separator + licenseName;
            if (attribution.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return attribution[..^suffix.Length].TrimEnd();
            }
        }

        return attribution;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static ImageCreditLookupException CreateHttpException(HttpStatusCode statusCode, string serviceName)
    {
        return statusCode == HttpStatusCode.TooManyRequests
            ? new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} is rate limiting image credit requests.")
            : new ImageCreditLookupException(StatusCodes.Status502BadGateway,
                $"{serviceName} could not provide image credit information.");
    }

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex OpenverseUuid();

    [GeneratedRegex(
        "^/(?:[a-zA-Z]{2,3}/)?image/(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})/?$")]
    private static partial Regex OpenversePath();
}